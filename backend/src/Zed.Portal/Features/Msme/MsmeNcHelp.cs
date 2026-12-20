using System.Data.Common;
using System.Text.RegularExpressions;
using Dapper;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;
using Zed.Core.Assessment;
using Zed.Core.Data;
using Zed.Portal.Features.Staff.Questionnaire;

namespace Zed.Portal.Features.Msme;

/// <summary>
/// 2026-12-04 (approved by the product owner): help on the applicant's open non-conformance, on the web's NC section
/// (read-only, <see cref="MsmeAssessmentReportController"/>) and on the ZED MSME app's NC screen (<see cref="MsmeAppNcHelpController"/>).
/// Per requirement of the open NC round: its purpose (dbo.Requirements.Purpose) and the Admin's video (dbo.Requirements.VideoUrl,
/// one per requirement, played inside the page / app, never a download). Per checkpoint the assessor answered No or Partial: the
/// answer, the assessor's remark, "What to do" (the ticked actions, else the Admin's actions needed: the unit's copy made when the level
/// was paid, MsmeOptions.PaidActionsNeeded of migration 0253, else dbo.Options.ActionsNeeded) and
/// the "Suggested templates": the Admin's sample copies of the checkpoint's evidences (dbo.Evidences.SampleFile, files in
/// Uploads/EvidenceSamples). Only what the Admin entered is sent. Nothing is written. 2026-12-15 (the user: the NC screen "is not as per instruction
/// (checkpoint wise)" on a Bronze Desktop + Onsite case): every level, Bronze too; since 2026-11-15 any level can have a flow
/// with NC rounds, and a case without one has no open round here.
/// <para>
/// The open round is the unit's latest MsmeRequirements round (NcCount); its requirements still waiting for the assessor (no Yes
/// yet) are the open NC. The answers that raised them are those of the round before: the site / remote final submit copies the
/// checkpoints into each round (so round n - 1's rows hold the answers that raised round n), the desktop's does not (then the
/// first copy, round 0, holds the latest answers). The site / remote answer is used when there is one, else the desktop's.
/// Surveillance types read ZED_SURVEILLANCE (its units' rows and its own questionnaire) with the level's code.
/// </para>
/// </summary>
public static partial class MsmeNcHelp
{
    // ------------------------------------------------------------------ SQL

    /// <summary>The open NC round's requirements (R) and the round whose checkpoint rows hold the answers that raised them.</summary>
    private static string OpenRound(string db) => $"""
        WITH N AS (
            SELECT MAX(ISNULL(n.NcCount, 0)) AS Nc FROM {db}.MsmeRequirements n WHERE n.ZedId = @ZedId AND n.SectionType = @Certification
        ), R AS (
            SELECT CAST(r.Id AS bigint) AS RequirementRowId, r.RequirementId, r.RequirementName, r.SectionType,
                LTRIM(RTRIM(r.SectionCode)) AS Sc, LTRIM(RTRIM(r.RequirementCode)) AS Rc, N.Nc
            FROM {db}.MsmeRequirements r CROSS JOIN N
            WHERE r.ZedId = @ZedId AND r.SectionType = @Certification AND N.Nc > 0 AND ISNULL(r.NcCount, 0) = N.Nc
              AND ISNULL(r.Conformance, '') <> 'Yes' AND ISNULL(r.SaConformance, '') <> 'Yes'
        )
        """;

    /// <param name="db">The database's schema: "dbo" (main) or "ZED_SURVEILLANCE.dbo" (surveillance types).</param>
    public static string RequirementsSql(string db) => OpenRound(db) + $"""

        SELECT R.RequirementRowId, R.Sc AS SectionCode, R.Rc AS RequirementCode, R.RequirementName, CAST(R.Nc AS int) AS NcCount,
            q.Purpose, q.VideoUrl
        FROM R
        OUTER APPLY (SELECT TOP 1 CAST(LTRIM(RTRIM(x.Purpose)) AS nvarchar(500)) AS Purpose, CAST(LTRIM(RTRIM(x.VideoUrl)) AS nvarchar(500)) AS VideoUrl
            FROM {db}.Requirements x
            WHERE x.SectionType = R.SectionType AND LTRIM(RTRIM(x.SectionCode)) = R.Sc AND LTRIM(RTRIM(x.RequirementCode)) = R.Rc
            ORDER BY CASE WHEN x.Id = R.RequirementId THEN 0 ELSE 1 END, x.Id) q
        ORDER BY TRY_CAST(R.Sc AS int), R.Sc, TRY_CAST(R.Rc AS int), R.Rc;
        """;

    /// <summary>
    /// The checkpoints of the open requirements as answered in the round that raised them, with the questionnaire's checkpoint
    /// (matched within the requirement as <see cref="CheckpointAnswers"/> does: id and text, text, id, then number).
    /// </summary>
    public static string CheckpointsSql(string db) => OpenRound(db) + $"""
        , X AS (
            SELECT x.Id, x.ZedId, x.OptionId, x.OptionCode, x.OptionName, x.SectionType, x.DaAnswer, x.DaActions, x.DaRemarks, x.SaAnswer, x.SaActions, x.SaRemarks,
                LTRIM(RTRIM(x.SectionCode)) AS Sc, LTRIM(RTRIM(x.RequirementCode)) AS Rc, ISNULL(x.NcCount, 0) AS Nc
            FROM {db}.MsmeOptions x WHERE x.ZedId = @ZedId AND x.SectionType = @Certification
        )
        SELECT R.RequirementRowId, CAST(X.Id AS bigint) AS Id, LTRIM(RTRIM(X.OptionCode)) AS OptionCode, X.OptionName,
            X.DaAnswer, X.DaActions, X.DaRemarks, X.SaAnswer, X.SaActions, X.SaRemarks, COALESCE(p.PaidActionsNeeded, m.ActionsNeeded) AS ActionsNeeded, m.MasterOptionCode
        FROM R JOIN X ON X.Sc = R.Sc AND X.Rc = R.Rc
            AND X.Nc = CASE WHEN EXISTS (SELECT 1 FROM X y WHERE y.Sc = R.Sc AND y.Rc = R.Rc AND y.Nc = R.Nc - 1) THEN R.Nc - 1 ELSE 0 END
        {CheckpointAnswers.PaidActionsApply(db)}
        OUTER APPLY (SELECT TOP 1 o.ActionsNeeded, CAST(LTRIM(RTRIM(o.OptionCode)) AS varchar(50)) AS MasterOptionCode FROM {db}.Options o
            WHERE o.SectionType = X.SectionType AND LTRIM(RTRIM(o.SectionCode)) = X.Sc AND LTRIM(RTRIM(o.RequirementCode)) = X.Rc
              AND (o.Id = X.OptionId OR o.OptionName = X.OptionName OR LTRIM(RTRIM(o.OptionCode)) = LTRIM(RTRIM(X.OptionCode)))
            ORDER BY CASE WHEN o.Id = X.OptionId AND o.OptionName = X.OptionName THEN 0 WHEN o.OptionName = X.OptionName THEN 1
                          WHEN o.Id = X.OptionId THEN 2 ELSE 3 END) m
        ORDER BY R.RequirementRowId, TRY_CAST(X.OptionCode AS int), X.OptionCode;
        """;

    /// <summary>The level's evidences with a sample copy, by the questionnaire's checkpoint (dbo.Evidences.OptionCode, migration 0034).</summary>
    public static string SamplesSql(string db) => $"""
        SELECT CAST(e.Id AS bigint) AS Id, CAST(LTRIM(RTRIM(e.SectionCode)) AS varchar(50)) AS SectionCode,
            CAST(LTRIM(RTRIM(e.RequirementCode)) AS varchar(50)) AS RequirementCode, CAST(LTRIM(RTRIM(e.OptionCode)) AS varchar(50)) AS OptionCode,
            e.EvidenceName, CAST(LTRIM(RTRIM(e.SampleFile)) AS varchar(200)) AS SampleFile
        FROM {db}.Evidences e
        WHERE e.SectionType = @Certification AND NULLIF(LTRIM(RTRIM(e.SampleFile)), '') IS NOT NULL AND NULLIF(LTRIM(RTRIM(e.OptionCode)), '') IS NOT NULL
        ORDER BY TRY_CAST(e.EvidenceCode AS int), e.Id;
        """;

    public sealed class RequirementRow
    {
        public long RequirementRowId { get; init; }
        public string? SectionCode { get; init; }
        public string? RequirementCode { get; init; }
        public string? RequirementName { get; init; }
        public int NcCount { get; init; }
        public string? Purpose { get; init; }
        public string? VideoUrl { get; init; }
    }

    public sealed class CheckpointRow
    {
        public long RequirementRowId { get; init; }
        public long Id { get; init; }
        public string? OptionCode { get; init; }
        public string? OptionName { get; init; }
        public string? DaAnswer { get; init; }
        public string? DaActions { get; init; }
        public string? DaRemarks { get; init; }
        public string? SaAnswer { get; init; }
        public string? SaActions { get; init; }
        public string? SaRemarks { get; init; }
        public string? ActionsNeeded { get; init; }
        public string? MasterOptionCode { get; init; }
    }

    public sealed class SampleRow
    {
        public long Id { get; init; }
        public string? SectionCode { get; init; }
        public string? RequirementCode { get; init; }
        public string? OptionCode { get; init; }
        public string? EvidenceName { get; init; }
        public string? SampleFile { get; init; }
    }

    // ------------------------------------------------------------------ answer

    /// <param name="Kind">"youtube" (played through youtube-nocookie.com's embed), "file" (a video file, in a player) or "page"
    /// (another https page, in a frame that allows no downloads or pop-ups).</param>
    /// <param name="Src">The address to play: the embed address for YouTube, else the Admin's own.</param>
    public sealed record Video(string Kind, string Src);

    /// <param name="Id">The questionnaire evidence's id: what the download endpoints take.</param>
    /// <param name="Name">The evidence's name.</param>
    /// <param name="FileType">The file's extension without the dot (pdf, jpg, png, docx, xlsx).</param>
    /// <param name="FileName">The name the download is saved under.</param>
    public sealed record Template(long Id, string Name, string FileType, string FileName);

    /// <param name="Answer">"No" or "Partial".</param>
    /// <param name="WhatToDo">The actions the assessor ticked, else the Admin's actions needed; empty when the Admin gave none.</param>
    public sealed record Checkpoint(string OptionCode, string Text, string Answer, string? Remarks, List<string> WhatToDo, List<Template> Templates);

    public sealed record Requirement(string SectionCode, string RequirementCode, string? RequirementName, string? Purpose, Video? Video,
        List<Checkpoint> Checkpoints);

    /// <param name="NcCount">The open round (0: none).</param>
    public sealed record Report(string Certification, int NcCount, List<Requirement> Requirements);

    // ------------------------------------------------------------------ reading

    /// <summary>
    /// 2026-12-15: every type has the help (before, not Bronze: its flows then had no NC rounds). A case without an open NC round
    /// gets none from <see cref="RequirementsSql"/>.
    /// </summary>
    public static bool Applies(string type) => !string.IsNullOrWhiteSpace(type);

    /// <summary>The database a type is read from and its level code there (surveillance: ZED_SURVEILLANCE, "SilverSurveillance" → "Silver").</summary>
    public static (string Db, string Level) Source(string type) =>
        (MsmeAssessmentReportController.NumbersMaster(type), type.Replace("Surveillance", "", StringComparison.OrdinalIgnoreCase));

    /// <summary>The help on the unit's open NC of the type; empty (NcCount 0) without an NC, or when the columns are missing.</summary>
    public static async Task<Report> LoadAsync(ISqlExecutor db, string zedId, string type, ILogger log, CancellationToken ct, string? ownHost = null)
    {
        if (!Applies(type)) return new Report(type, 0, []);
        var (schema, level) = Source(type);
        var args = new { ZedId = Ansi(zedId), Certification = Ansi(level) };
        try
        {
            var requirements = await db.QuerySqlAsync<RequirementRow>(RequirementsSql(schema), args, ct);
            if (requirements.Count == 0) return new Report(type, 0, []);
            var checkpoints = await db.QuerySqlAsync<CheckpointRow>(CheckpointsSql(schema), args, ct);
            var samples = await db.QuerySqlAsync<SampleRow>(SamplesSql(schema), new { Certification = Ansi(level) }, ct);
            return Build(type, requirements, checkpoints, samples, ownHost);
        }
        catch (Exception ex) when (ex is DbException or System.Data.DataException or InvalidCastException or FormatException)
        {
            log.LogWarning(ex, "NC help of {ZedId} {Type} not read (are migrations 0034, 0039 and 0056 applied?)", zedId, type);
            return new Report(type, 0, []);
        }
    }

    public static Report Build(string type, IReadOnlyList<RequirementRow> requirements, IReadOnlyList<CheckpointRow> checkpoints, IReadOnlyList<SampleRow> samples,
        string? ownHost = null)
    {
        var list = new List<Requirement>();
        foreach (var r in requirements)
        {
            var sc = Trim(r.SectionCode) ?? "";
            var rc = Trim(r.RequirementCode) ?? "";
            var points = new List<Checkpoint>();
            var rows = checkpoints.Where(c => c.RequirementRowId == r.RequirementRowId).ToList();
            // 2026-12-15 (the user: "Both are different assessment, do not link ... We treat site assessment as a own entity"): the
            // NC comes from one stage, so its answers only. A requirement the visit answered is the visit's NC (a case with a visit
            // raises NCs there only); else the desktop's. Before, a checkpoint the visit left blank showed the desktop's answer.
            // 2026-12-20: the same rule picks the checkpoints the ZED MSME app's NC screens show (NcRaisedCheckpoints).
            var fromVisit = NcRaisedCheckpoints.FromVisit(rows.Select(c => c.SaAnswer));
            foreach (var c in rows)
            {
                var answer = CheckpointAnswers.Normalise(fromVisit ? c.SaAnswer : c.DaAnswer);
                if (answer is not (CheckpointAnswers.No or CheckpointAnswers.Partial)) continue;
                var ticked = Lines(fromVisit ? c.SaActions : c.DaActions);
                var remarks = Trim(fromVisit ? c.SaRemarks : c.DaRemarks);
                var master = Trim(c.MasterOptionCode);
                var templates = master is null ? [] : samples
                    .Where(s => Trim(s.SectionCode) == sc && Trim(s.RequirementCode) == rc && Trim(s.OptionCode) == master)
                    .Select(ToTemplate).OfType<Template>().ToList();
                points.Add(new Checkpoint(Trim(c.OptionCode) ?? "", Trim(c.OptionName) ?? "", answer, remarks,
                    ticked.Count > 0 ? ticked : Lines(c.ActionsNeeded), templates));
            }
            list.Add(new Requirement(sc, rc, Trim(r.RequirementName), Trim(r.Purpose), VideoOf(r.VideoUrl, ownHost), points));
        }
        return new Report(type, requirements.Max(r => r.NcCount), list);
    }

    private static Template? ToTemplate(SampleRow s)
    {
        var file = Trim(s.SampleFile);
        if (file is null || !QuestionnaireController.IsSampleName(file)) return null;
        var extension = Path.GetExtension(file).TrimStart('.');
        var name = Trim(s.EvidenceName) ?? "Template";
        return new Template(s.Id, name, extension, DownloadName(name, extension));
    }

    /// <summary>The evidence's name as a file name (letters, digits, spaces, dots, dashes; at most 80 characters) with the sample's extension.</summary>
    internal static string DownloadName(string name, string extension)
    {
        var safe = new string(name.Select(ch => char.IsLetterOrDigit(ch) && ch < 128 || ch is ' ' or '-' or '_' ? ch : '_').ToArray()).Trim(' ', '_');
        if (safe.Length > 80) safe = safe[..80].TrimEnd(' ', '_');
        return (safe.Length == 0 ? "Template" : safe) + "." + extension;
    }

    // ------------------------------------------------------------------ video

    [GeneratedRegex(@"^[A-Za-z0-9_-]{11}$")]
    private static partial Regex YouTubeId();

    private static readonly string[] VideoExtensions = [".mp4", ".webm", ".ogg", ".ogv", ".m4v", ".mov"];

    /// <summary>
    /// How the Admin's video is played, or null when it cannot be (no address, not a web address, or a non-YouTube page over http,
    /// which an https page cannot frame). YouTube becomes youtube-nocookie.com's embed address (no link out to YouTube).
    /// 2026-12-19 (security audit L-11): never a page of the portal's own address (<paramref name="ownHost"/>): a frame of the
    /// same origin could reach the applicant's signed-in page. The web page frames other pages without same-origin rights.
    /// </summary>
    public static Video? VideoOf(string? url, string? ownHost = null)
    {
        if (!RequirementVideos.IsWebAddress(url)) return null;
        var u = new Uri(url!.Trim());
        if (YouTubeVideoId(u) is { } id) return new Video("youtube", $"https://www.youtube-nocookie.com/embed/{id}");
        if (u.Scheme != Uri.UriSchemeHttps) return null;
        var kind = VideoExtensions.Any(e => u.AbsolutePath.EndsWith(e, StringComparison.OrdinalIgnoreCase)) ? "file" : "page";
        if (kind == "page" && !string.IsNullOrEmpty(ownHost) && string.Equals(u.Host, ownHost, StringComparison.OrdinalIgnoreCase)) return null;
        return new Video(kind, u.AbsoluteUri);
    }

    /// <summary>The video id of a YouTube address (watch?v=, youtu.be/, /embed/, /shorts/, /live/, /v/), else null.</summary>
    public static string? YouTubeVideoId(Uri u)
    {
        var host = u.Host.ToLowerInvariant();
        if (host.StartsWith("www.", StringComparison.Ordinal)) host = host[4..];
        if (host.StartsWith("m.", StringComparison.Ordinal)) host = host[2..];
        string? id = null;
        var segments = u.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (host == "youtu.be") id = segments.FirstOrDefault();
        else if (host is "youtube.com" or "youtube-nocookie.com" or "music.youtube.com")
        {
            if (segments.Length >= 2 && segments[0] is "embed" or "shorts" or "live" or "v") id = segments[1];
            else if (segments.Length == 1 && segments[0] == "watch")
                id = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(u.Query).TryGetValue("v", out var v) ? v.ToString() : null;
        }
        return id is not null && YouTubeId().IsMatch(id) ? id : null;
    }

    // ------------------------------------------------------------------ sample download

    /// <summary>
    /// The sample copy behind a "Suggested template" of the unit's open NC, served as a download; 404 for any other evidence
    /// (another unit's, a checkpoint answered Yes, a closed round). The server picks the file: the questionnaire's
    /// SampleFile, checked as a sample name, inside Uploads/EvidenceSamples.
    /// </summary>
    public static async Task<IActionResult> SampleAsync(ControllerBase controller, ISqlExecutor db, string storageRoot, string zedId, string type, long evidenceId,
        ILogger log, CancellationToken ct)
    {
        var report = await LoadAsync(db, zedId, type, log, ct);
        var template = report.Requirements.SelectMany(r => r.Checkpoints).SelectMany(c => c.Templates).FirstOrDefault(t => t.Id == evidenceId);
        if (template is null) return controller.NotFound();
        var (schema, level) = Source(type);
        var file = (await db.QuerySqlAsync<SampleRow>(SamplesSql(schema), new { Certification = Ansi(level) }, ct))
            .FirstOrDefault(s => s.Id == evidenceId)?.SampleFile?.Trim();
        if (file is null || !QuestionnaireController.IsSampleName(file)) return controller.NotFound();
        var path = MsmeFilePaths.Resolve(storageRoot, $"{QuestionnaireController.SamplesFolder}/{file}");
        if (path is null || !File.Exists(path))
        {
            log.LogInformation("Sample copy {File} of evidence {Id} ({Type}) is missing from storage", file, evidenceId, type);
            return controller.NotFound();
        }
        var fileType = QuestionnaireController.SampleTypes.First(t => file.EndsWith(t.Extension, StringComparison.Ordinal));
        controller.Response.Headers.XContentTypeOptions = "nosniff";
        controller.Response.Headers.CacheControl = "private, no-store";
        controller.Response.Headers.ContentDisposition = new ContentDispositionHeaderValue("attachment") { FileNameStar = template.FileName }.ToString();
        return controller.PhysicalFile(path, fileType.ContentTypes[0]);
    }

    // ------------------------------------------------------------------ helpers

    private static string? Trim(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static List<string> Lines(string? stored) =>
        (stored ?? "").Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    private static DbString Ansi(string value) => new() { Value = value, IsAnsi = true, Length = 50 };
}
