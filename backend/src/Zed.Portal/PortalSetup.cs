using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.Extensions.Options;
using Zed.Core.Http;
using Zed.Portal.Features.Documents;
using Zed.Portal.Features.Msme;
using Zed.Portal.Features.Payments;
using Zed.Portal.Features.Payments.Mobile;

namespace Zed.Portal;

public static class PortalSetup
{
    /// <summary>Feature services shared by all hosts, and the controller filter for <paramref name="system"/>.</summary>
    public static WebApplicationBuilder AddPortal(this WebApplicationBuilder builder, PortalSystem system)
    {
        var services = builder.Services;
        var config = builder.Configuration;
        services.AddSingleton(new PortalHost(system));
        // 2026-12-17: where an earlier handholding round's files are moved when it is kept aside (HandholdingRoundFiles).
        Features.Msme.Handholding.HandholdingRoundFiles.Configure(builder.Environment.ContentRootPath,
            config.GetSection(PortalOptions.Section)[nameof(PortalOptions.StorageRoot)] ?? new PortalOptions().StorageRoot,
            config[Features.Consultancy.Milestones.MilestoneFiles.AppRootSetting]);

        var assembly = typeof(PortalSetup).Assembly;
        services.AddControllers().ConfigureApplicationPartManager(m =>
        {
            if (!m.ApplicationParts.OfType<AssemblyPart>().Any(p => p.Assembly == assembly))
                m.ApplicationParts.Add(new AssemblyPart(assembly));
            m.FeatureProviders.Add(new PortalControllerFilter(system, assembly));
        });

        services.Configure<UdyamOptions>(config.GetSection(UdyamOptions.Section));
        services.AddHttpClient<IUdyamClient, UdyamClient>(c => c.Timeout = TimeSpan.FromSeconds(30))
            .ConfigurePrimaryHttpMessageHandler(sp => new HttpClientHandler
            {
                ServerCertificateCustomValidationCallback = sp.GetRequiredService<IOptions<UdyamOptions>>().Value.AllowInvalidCertificate
                    ? HttpClientHandler.DangerousAcceptAnyServerCertificateValidator
                    : UdyamCertificateTrust.Validate,
            });
        if (config.GetValue<bool>("Udyam:UseSampleData"))
        {
            if (!builder.Environment.IsDevelopment())
                throw new InvalidOperationException("Udyam:UseSampleData is only allowed in the Development environment.");
            services.AddSingleton<IUdyamClient, SampleUdyamClient>();
        }
        services.AddSingleton<RegistrationSessionStore>();
        services.AddScoped<MsmeRegistrationService>();
        services.AddSingleton<AppRegistrationStore>();

        services.Configure<ProteanGstinOptions>(config.GetSection(ProteanGstinOptions.Section));
        services.AddHttpClient<IGstinVerifier, ProteanGstinVerifier>(c => c.Timeout = TimeSpan.FromSeconds(30));
        services.Configure<UdyamiBharatOptions>(config.GetSection(UdyamiBharatOptions.Section));
        services.AddHttpClient<IUdyamiBharatVerifier, UdyamiBharatVerifier>(c => c.Timeout = TimeSpan.FromSeconds(20));
        // Professional verification by another portal's API (Settings → Professional Verification). No request logging:
        // the address carries the certificate number and PAN with GET, and the key travels in a header.
        services.AddHttpClient<Features.Staff.Users.IProfessionalApiClient, Features.Staff.Users.ProfessionalApiClient>(c => c.Timeout = TimeSpan.FromSeconds(10))
            .RemoveAllLoggers();
        services.AddScoped<PaymentCompletion>();
        services.AddScoped<PanCorrectionNotice>();
        services.AddScoped<SurveillancePaymentCompletion>();
        MobilePaymentsSetup.AddMobilePayments(services, config);
        services.AddSingleton<PledgeCertificateService>();
        services.AddScoped<IAssessmentDocuments, AssessmentDocuments>();
        // 2026-11-15: the reports as pages (no stored PDF) and their signed links and photo addresses.
        services.AddSingleton<Features.Documents.ReportLinks>();
        services.AddScoped<Features.Documents.ReportPages>();
        services.AddScoped<Features.Staff.PasswordReset.StaffPasswordResets>();
        services.AddScoped<Features.Msme.MsmePasswordResets>();
        services.AddScoped<Features.Msme.MsmeAccountFinder>();
        services.AddScoped<Features.Msme.MsmeProfileService>();
        services.AddScoped<Features.Msme.Handholding.MilestoneOtp>();

        // Sub-users (operation admins of MasterAdmins, sub-users of agencies): checked on every request.
        services.AddMemoryCache();
        services.AddScoped<Features.Staff.SubUsers.SubUserStore>();
        // 2026-12-10: block durations (migration 0157): logins whose block has ended are unblocked and mailed.
        services.AddScoped<Features.Staff.Users.BlockExpirySweep>();
        services.AddHostedService<Features.Staff.Users.BlockExpirySweepService>();
        // The scope of Master Admin and Ministry logins (migration 0057).
        services.AddScoped<Features.Staff.Users.LoginScopes>();
        // Financial assistance: round-robin allotment to agencies (2026-11-08), and its sweep on the main portal.
        services.AddScoped<Features.Staff.Schemes.FaAutoAllotment>();
        // 2026-11-19: an agency's rejection of an allotment with a reason; re-allotted by round robin when the reason says so.
        services.AddScoped<Features.Staff.Assessment.AgencyRejections>();
        // 2026-12-04: the agency acceptance window (migration 0136): reminders and the re-allotment of units not accepted in time.
        services.AddScoped<Features.Staff.Assessment.AgencyAcceptance>();
        if (Features.Staff.Assessment.AgencyAcceptance.Supported(system)) services.AddHostedService<Features.Staff.Assessment.AgencyAcceptanceSweepService>();
        // 2026-12-18 (0251): the agency's mail of a round-robin allotment at a unit's final submit (the Admin's template), main only.
        services.AddScoped<Features.Staff.Assessment.AllotmentMails>();
        if (system == PortalSystem.Main) services.AddHostedService<Features.Staff.Assessment.AllotmentMailSweepService>();
        // 2026-12-15 (the user): NCs past their date to partial rejection, and partial rejections not reviewed in 15 days rejected.
        if (system is PortalSystem.Main or PortalSystem.Surveillance) services.AddHostedService<Features.Staff.Monitoring.PartialRejectionSweepService>();
        // 2026-12-29 (the user): paid fees with an invoice number that did not reach the finance system.
        services.AddScoped<Features.Payments.InvoicePostings>();
        if (system == PortalSystem.Main) services.AddHostedService<Features.Payments.InvoicePostingSweepService>();
        // 2026-11-20: incentive schemes the Admin defines (Features/Incentives, migration 0105).
        services.AddScoped<Features.Incentives.SchemeStore>();
        // 2026-12-03 (approved TAT dashboard): the cases of the four modules, kept for a few minutes.
        services.AddScoped<Features.Staff.TatDashboard.TatDashboardData>();
        // 2026-12-09 (approved Financial dashboard): the amounts of every module, kept a few minutes.
        services.AddScoped<Features.Staff.FinancialDashboard.FinancialDashboardData>();
        // 2026-12-05: the daily mail of the cases past the TAT to their holders (each portal its own module; off until the Admin turns it on).
        services.AddScoped<Features.Staff.TatDashboard.TatOverdueMail>();
        services.AddHostedService<Features.Staff.TatDashboard.TatOverdueMailService>();
        // 2026-12-03 (approved MIS module): the MIS figures (live counts kept a few minutes; frozen months from their snapshots).
        services.AddScoped<Features.Staff.Mis.MisData>();
        // 2026-11-25: the applicant's side of the schemes, shared by the web page and the ZED MSME app (app sign-in token).
        services.AddScoped<Features.Incentives.Applicant.SchemeApplicantService>();
        services.AddScoped<Features.Incentives.Applicant.BenefitPayments>();
        services.AddScoped<Features.Incentives.ISchemeWorkflow, Features.Incentives.Staff.SchemeWorkflow>();
        services.AddScoped<Features.Incentives.Staff.SchemeAllotment>();
        services.AddScoped<Features.Incentives.Staff.SchemeSweep>();
        services.AddScoped<Features.Incentives.Staff.SchemeNotifier>();
        // 2026-11-20 (incentive schemes, phase 2): the onsite round robin by state and district.
        services.AddScoped<Features.Incentives.Onsite.OnsiteAllotment>();
        // Corrections past their due date; applications held for a suspended / withdrawn certificate go on (main only).
        if (system == PortalSystem.Main) services.AddHostedService<Features.Incentives.Staff.SchemeSweepService>();
        // 2026-12-03 (Feedback module): signed answer links, the module's mails, and the main-only sweep of step events.
        services.AddSingleton<Features.Feedback.FeedbackLinks>();
        services.AddScoped<Features.Feedback.FeedbackMailer>();
        services.AddScoped<Features.Feedback.FeedbackSweep>();
        if (system == PortalSystem.Main) services.AddHostedService<Features.Feedback.FeedbackSweepService>();
        // 2026-12-05 (MIS owner e-mail links, 0141): the signed monthly links of the owners without a login, their mails, and the main-only sweep.
        services.AddSingleton<Features.Staff.Mis.MisOwnerLinks>();
        services.AddScoped<Features.Staff.Mis.MisOwnerLinkMailer>();
        if (system == PortalSystem.Main) services.AddHostedService<Features.Staff.Mis.MisOwnerLinkSweepService>();
        // 2026-12-03 (Ratings, migration 0130): the monthly ratings, worked out on main (the current month every 6 hours).
        services.AddScoped<Features.Ratings.RatingEngine>();
        if (system == PortalSystem.Main) services.AddHostedService<Features.Ratings.RatingsSweepService>();
        // 2027-01-02 (rule 108): the numbers of the public counters page, counted every hour from 6 AM to 10 PM (main only).
        services.AddScoped<Features.PublicWebsite.PublicCounterCounting>();
        if (system == PortalSystem.Main) services.AddHostedService<Features.PublicWebsite.PublicCountersService>();
        // 2027-01-02 (rule 101): the incentives given, read for the public page and kept for some minutes.
        services.AddSingleton<Features.PublicWebsite.PublicIncentiveData>();
        // States of the LG Directory masters for every drop-down and check (2026-11-08).
        services.AddHostedService<Features.Staff.Masters.StateMasterRefresher>();
        if (system == PortalSystem.Main) services.AddHostedService<Features.Staff.Schemes.FaAutoAllotmentSweep>();
        // 2027-01-02 (rule 107): the public list of certified units (main only).
        services.AddScoped<Features.PublicWebsite.CertifiedList>();
        services.AddScoped<Features.PublicWebsite.CertifiedListUnit>();
        if (system == PortalSystem.Main) services.AddHostedService<Features.PublicWebsite.CertifiedListService>();
        services.AddScoped<Features.Staff.Users.ScopedUnits>();
        services.AddScoped<Features.Staff.Dashboard.DeactivatedUnits>();
        builder.Services.AddScoped<Features.Staff.Dashboard.UnitBlocks>();
        services.AddScoped<Features.Staff.SubUsers.SubUserAccessFilter>();
        services.Configure<Microsoft.AspNetCore.Mvc.MvcOptions>(o => o.Filters.AddService<Features.Staff.SubUsers.SubUserAccessFilter>());
        // Master Admin / Ministry logins with a scope: units outside it answer 404 (migration 0057).
        // Dashboard Admins: only the screens the Admin ticked (migration 0058).
        services.AddScoped<Features.Staff.Users.DashboardScreenFilter>();
        services.Configure<Microsoft.AspNetCore.Mvc.MvcOptions>(o => o.Filters.AddService<Features.Staff.Users.DashboardScreenFilter>());
        // 2026-11-24: Incentives Master Admins (and their Operation Admins): only the incentive screens.
        services.AddScoped<Features.Staff.Users.IncentivesAdminFilter>();
        services.Configure<Microsoft.AspNetCore.Mvc.MvcOptions>(o => o.Filters.AddService<Features.Staff.Users.IncentivesAdminFilter>());
        services.AddScoped<Features.Staff.Users.ScopeAccessFilter>();
        services.Configure<Microsoft.AspNetCore.Mvc.MvcOptions>(o => o.Filters.AddService<Features.Staff.Users.ScopeAccessFilter>());
        // 2026-12-10: a sub-user's case decisions name it on the History lines they write (after the scope check).
        services.AddScoped<Features.Staff.SubUsers.SubUserHistoryFilter>();
        services.Configure<Microsoft.AspNetCore.Mvc.MvcOptions>(o => o.Filters.AddService<Features.Staff.SubUsers.SubUserHistoryFilter>());
        // 2026-12-30 (rule 46): the requests the apps send to a portal (registration, incentive schemes) refuse emoji, as the Mobile API does;
        // and so do the web pages' own requests (the user: "In all the text boxes, emojis should be refused").
        services.Configure<Microsoft.AspNetCore.Mvc.MvcOptions>(o => o.Filters.Add<Zed.Core.Mobile.NoEmojiFilter>());
        return builder;
    }
}
