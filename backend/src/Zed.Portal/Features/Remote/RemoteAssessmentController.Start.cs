using System.Data.Common;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Zed.Core.Data;
using Zed.Core.Forms;
using Zed.Core.Http;
using Zed.Portal.Features.Staff.Assessment;
using Zed.Portal.Features.Staff.Monitoring;

namespace Zed.Portal.Features.Remote;

/// <summary>
/// 2026-12-29 (the user, old-versus-new rule 33: "Why this gap in the new system? It should not be there"): the "Start Assessment"
/// step of a remote assessment. The old page's button marked the assessment started (JoinRoomStatus), which opens Proceed for the
/// unit in the ZED MSME app, and opened the Twilio video room; it went away with the video room, and the unit then waited until
/// the assessor joined the meeting or saved a first answer, with nothing on either screen saying so.
/// <para>
/// The lead assessor now starts it here (<see cref="Start"/>). "Join meeting" and the first saved change still start one whose step
/// was skipped (<see cref="ForAssessor"/>). Whichever comes first starts it once: the unit gets one mail and the case one history
/// line. The page then shows which details of the unit's Remote Assessment form have arrived (<see cref="Unit"/>).
/// </para>
/// <para>Main's remote assessments only: an onsite case is started by the ZED SA app, and on a surveillance the unit sends nothing from its app.</para>
/// </summary>
public sealed partial class RemoteAssessmentController
{
    /// <summary>The start of a remote assessment, on its page while the first assessment is open; null for every other case.</summary>
    /// <param name="Started">Proceed is open for the unit.</param>
    /// <param name="Details">What the unit sends from the app (the Admin's Remote Assessment form), and whether it has arrived.</param>
    public sealed record RemoteStart(bool Started, IReadOnlyList<UnitDetail> Details);

    public sealed record UnitDetail(string Key, string Label, bool Received);

    /// <summary>GET …/unit: the start and the unit's representative, asked for again while the page waits for them.</summary>
    public sealed record UnitArrival([property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] RemoteStart? Start, IReadOnlyList<Selfie> Selfies);

    public sealed class UnitRow
    {
        public string? RepresentativeName { get; init; }
        public string? Designation { get; init; }
        public string? PhotoPath { get; init; }
        public string? SitePhotoPath { get; init; }
    }

    /// <summary>The unit's latest Remote Assessment form of the case (a renewal's or a rejected case's rows have another ZED ID).</summary>
    public const string UnitRowSql =
        "SELECT TOP (1) RepresentativeName, Designation, PhotoPath, SitePhotoPath FROM dbo.MsmeSelfies " +
        "WHERE ZedId = @ZedId AND Certification = @Certification ORDER BY Id DESC;";

    /// <summary>Starts it once: 1 row for the call that did, 0 for every other (already started, or past the first assessment).</summary>
    public const string StartSql =
        "UPDATE dbo.MsmeCertifications SET JoinRoomStatus = 1 WHERE Id = @Id AND CertificationStatus = 9 AND ISNULL(JoinRoomStatus, 0) <> 1;";

    /// <summary>A main case assessed remotely (not an onsite review, not a surveillance).</summary>
    private bool IsRemoteCase(RemoteRecord r) => !MeetingMode && !OnsiteReview(r);

    /// <summary>
    /// POST …/start: the lead assessor starts the remote assessment. A second start, or one of a case already past it, changes
    /// nothing. The co-assessor gets 403 (<see cref="ForAssessor"/>).
    /// </summary>
    [HttpPost("start")]
    public async Task<ActionResult<MessageResponse>> Start(string zedId, string certification, CancellationToken ct)
    {
        var (_, record, error) = await ForViewer(zedId, certification, ct);
        if (error is not null) return error;
        if (!IsRemoteCase(record!)) return this.Problem400("Only a remote assessment is started here.");
        (_, _, error) = await ForAssessor(zedId, certification, ct, roundWork: true);
        if (error is not null) return error;
        return new MessageResponse("Assessment started. The unit can now proceed in the ZED MSME app.");
    }

    [HttpGet("unit")]
    public async Task<ActionResult<UnitArrival>> Unit(string zedId, string certification, CancellationToken ct)
    {
        var (level, record, error) = await ForViewer(zedId, certification, ct);
        if (error is not null) return error;
        if (!IsRemoteCase(record!)) return new UnitArrival(null, []);
        var row = await UnitRowAsync(zedId, level!, ct);
        return new UnitArrival(await StartOfAsync(zedId, level!, record!, row, ct), row is null ? [] :
        [
            new Selfie(UnitFile(zedId, level!, row.PhotoPath), NullIfEmpty(row.RepresentativeName), NullIfEmpty(row.Designation))
                { SitePhotoUrl = UnitFile(zedId, level!, row.SitePhotoPath) },
        ]);
    }

    private static string? UnitFile(string zedId, string level, string? path) =>
        string.IsNullOrWhiteSpace(path) ? null : RemoteFiles.Url(zedId, level, "/mobileapi/" + path.TrimStart('/', '\\'));

    /// <summary>
    /// The first assessment of a remote case, started by nobody yet: marks it started, tells the unit and leaves the history line.
    /// Only the call whose update changed the row does the last two, so two saves at once send one mail.
    /// </summary>
    private async Task StartOnceAsync(string zedId, string level, RemoteRecord record, CancellationToken ct)
    {
        if (!IsRemoteCase(record) || record.CertificationStatus != 9 || record.JoinRoomStatus == 1) return;
        if (await db.ExecuteSqlAsync(StartSql, new { record.Id }, ct) == 0) return;
        log.LogInformation("Assessor {UserId} started the remote assessment of {ZedId} {Certification}", UserId, zedId, level);
        await CaseHistory.RecordAsync(db, log, long.MaxValue, zedId, level, CaseHistory.RemoteStarted,
            $"Remote assessment started by {CaseHistory.Who(IsLead(record) ? "Lead assessor" : "Co-assessor", ActorName, UserId)}.", null, ct);
        await CaseStepEmails.Create(HttpContext.RequestServices).RemoteStartedAsync(zedId, level, ct);
    }

    private async Task<RemoteStart?> StartOfAsync(string zedId, string level, RemoteRecord record, UnitRow? row, CancellationToken ct)
    {
        if (!IsRemoteCase(record) || record.CertificationStatus is not (9 or 13)) return null;
        var form = await HttpContext.RequestServices.GetRequiredService<AppForms>()
            .GetAsync(host.System, AppFormCatalogue.MsmeRemoteAssessment, ct, await AppFormUnit.ForAsync(db, zedId, level, ct));
        return new RemoteStart(record.JoinRoomStatus == 1 || record.CertificationStatus == 13, UnitDetailsOf(form, row));
    }

    /// <summary>The form's own questions the Admin asks of the unit, in the form's order and wording.</summary>
    internal static IReadOnlyList<UnitDetail> UnitDetailsOf(EffectiveAppForm? form, UnitRow? row) =>
        (form?.Fields ?? []).Where(f => f is { Active: true, Custom: false }).Select(f => (Field: f, Value: f.Key switch
        {
            "representativeName" => row?.RepresentativeName,
            "representativeDesignation" => row?.Designation,
            SelfieKey => row?.PhotoPath,
            "siteExteriorPhoto" => row?.SitePhotoPath,
            _ => null,
        })).Where(x => x.Field.Key is "representativeName" or "representativeDesignation" or SelfieKey or "siteExteriorPhoto")
        .Select(x => new UnitDetail(x.Field.Key, x.Field.Label, !string.IsNullOrWhiteSpace(x.Value))).ToList();

    private async Task<UnitRow?> UnitRowAsync(string zedId, string level, CancellationToken ct)
    {
        try
        {
            return (await db.QuerySqlAsync<UnitRow>(UnitRowSql, new { ZedId = AssessmentInput.Ansi(zedId), Certification = AssessmentInput.Ansi(level) }, ct)).FirstOrDefault();
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "The unit's remote assessment form of {ZedId} {Level} not read (is migration 0120 applied?)", zedId, level);
            return null;
        }
    }
}
