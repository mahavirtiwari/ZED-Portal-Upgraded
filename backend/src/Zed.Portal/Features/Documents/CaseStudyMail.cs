using Microsoft.Extensions.Options;
using Zed.Core.Email;
using Zed.Core.Http;
using Zed.Core.Maintenance;
using Zed.Portal.Features.Msme.Handholding;
using Zed.Portal.Features.Staff.Monitoring;
using Zed.Portal.Templates;

namespace Zed.Portal.Features.Documents;

/// <summary>
/// 2026-12-17 (handholding case study): when the unit accepts Milestone 3, a mail tells it the case study is ready, with the link of
/// its page (/msme/report/case-study/{level}, after the sign-in). Sent only while Admin → Case Study Settings lets the unit open it and
/// ticks the mail. A mail that fails is logged; the acceptance stands.
/// </summary>
public static class CaseStudyMail
{
    public const string Kind = "case-study";

    public static async Task SendAsync(IServiceProvider services, string zedId, string level, ILogger log, CancellationToken ct)
    {
        try
        {
            if (services.GetService<IMainSettings>() is not { } settings) return;
            var options = await CaseStudySettings.LoadAsync(settings, ct);
            if (!options.Unit || !options.Email) return;
            var to = await services.GetRequiredService<MilestoneOtp>().AddressAsync(zedId, ct);
            if (string.IsNullOrWhiteSpace(to))
            {
                log.LogWarning("Handholding {ZedId}/{Level}: the unit has no e-mail; the case study mail was not sent", zedId, level);
                return;
            }
            var portal = services.GetRequiredService<IOptions<PortalOptions>>().Value;
            var url = services.GetService<PortalHost>() is { } host
                ? CertificationCompletion.MsmeReportUrl(portal, host, Kind, level)
                : portal.PublicBaseUrl.TrimEnd('/') + $"/msme/report/{Kind}/{Uri.EscapeDataString(level)}";
            var name = HandholdingEligibility.Display(level);
            var html = await services.GetRequiredService<IHtmlTemplateRenderer>().RenderAsync<ConsultancyCaseStudyEmail>(new Dictionary<string, object?>
            {
                [nameof(ConsultancyCaseStudyEmail.ZedId)] = zedId,
                [nameof(ConsultancyCaseStudyEmail.Level)] = name,
                [nameof(ConsultancyCaseStudyEmail.CaseStudyUrl)] = url,
                [nameof(ConsultancyCaseStudyEmail.PublicBaseUrl)] = portal.PublicBaseUrl,
            });
            await services.GetRequiredService<IEmailSender>().SendAsync(
                new EmailMessage(to, $"Your {name} handholding case study - {zedId}", html, EmailProfiles.Certification), ct);
            log.LogInformation("Handholding {ZedId}/{Level}: case study mail sent", zedId, level);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "Handholding {ZedId}/{Level}: the case study mail could not be sent", zedId, level);
        }
    }
}
