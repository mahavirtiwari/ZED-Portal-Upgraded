using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Mobile;

namespace Zed.Portal.Features.Msme;

/// <summary>
/// 2026-12-04 (approved by the product owner): the help on the open NC for the ZED MSME app's NC screen, with the app's sign-in
/// token (<see cref="AppTokens.Header"/>, as <see cref="MsmeAppFilesController"/>); the same help as the web's NC section
/// (<see cref="MsmeNcHelp"/>). The ZED ID is always the token's unit. The app's NC replies and close are unchanged (mobile host).
/// <list type="bullet">
/// <item><c>GET /Msme/AppNcHelp?certification=Silver&amp;surveillance=false</c> → <c>{status: "1", help}</c> (help as the web's JSON, camelCase).</item>
/// <item><c>GET /Msme/AppNcSample?certification=Silver&amp;surveillance=false&amp;evidenceId=…</c> → the suggested template (download),
/// only one of the unit's own open NC; 404 otherwise.</item>
/// </list>
/// 401 when the token is not accepted (<see cref="MsmeAppToken.Refused"/>).
/// </summary>
public sealed class MsmeAppNcHelpController(
    ISqlExecutor db,
    IWebHostEnvironment env,
    IOptions<PortalOptions> portal,
    AppTokens tokens,
    ILogger<MsmeAppNcHelpController> log) : LegacyMobileController
{
    [HttpGet("/Msme/AppNcHelp")]
    public async Task<IActionResult> Help(string? certification, bool? surveillance, CancellationToken ct)
    {
        var (unit, check) = await MsmeAppToken.UnitAsync(Request, tokens, ct);
        if (unit is not { } zedId) return MsmeAppToken.Refused(this, check);
        if (Type(certification, surveillance) is not { } type) return new JsonResult(new { status = "0", errorMessage = "Invalid certification." });
        var help = await MsmeNcHelp.LoadAsync(db, zedId, type, log, ct, Request.Host.Host);
        return new JsonResult(new Dictionary<string, object?> { ["status"] = "1", ["help"] = help });
    }

    [HttpGet("/Msme/AppNcSample")]
    public async Task<IActionResult> Sample(string? certification, bool? surveillance, long? evidenceId, CancellationToken ct)
    {
        var (unit, check) = await MsmeAppToken.UnitAsync(Request, tokens, ct);
        if (unit is not { } zedId) return MsmeAppToken.Refused(this, check);
        if (Type(certification, surveillance) is not { } type || evidenceId is not { } id) return NotFound();
        return await MsmeNcHelp.SampleAsync(this, db, MsmeFilePaths.Root(env, portal.Value), zedId, type, id, log, ct);
    }

    /// <summary>The level as the web names it: "Silver", or "SilverSurveillance" for a surveillance round's NC; null when unknown.</summary>
    private static string? Type(string? certification, bool? surveillance)
    {
        var level = certification?.Trim() ?? "";
        if (level.EndsWith("Surveillance", StringComparison.OrdinalIgnoreCase)) level = level[..^"Surveillance".Length];
        return MsmeAssessment.TryCertification(surveillance == true ? level + "Surveillance" : level, out var type) ? type : null;
    }
}
