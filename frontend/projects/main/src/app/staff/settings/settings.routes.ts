import { Routes } from '@angular/router';
import { authGuard } from '@zed/shared';
import { StaffRole } from '../staff-menu';
import { staffMenuGuard } from '../assessment/assessment-shared';

const admin = authGuard('/staff', [StaffRole.Admin]);

/** Admin settings (children of `staff`, mounted at `staff/settings`). The API checks the role again. */
export const SETTINGS_ROUTES: Routes = [
  // 2026-12-17: /staff/settings on its own opens the first settings page (it rendered empty).
  { path: '', pathMatch: 'full', redirectTo: 'levels' },
  // New in V4: where "Contact ZED" goes.
  { path: 'links', title: 'ZED | Links', canActivate: [admin], loadComponent: () => import('./links').then((m) => m.LinksPage) },
  // 2027-01-02 (rule 108): what people see without login (main portal; the API refuses the others).
  { path: 'public-website', title: 'ZED | Public website', canActivate: [admin], loadComponent: () => import('./public-website').then((m) => m.PublicWebsitePage) },
  // New in V4: the certification levels' boxes (ZED-X included) and their certificate settings.
  { path: 'levels', title: 'ZED | Certification Levels', canActivate: [admin], loadComponent: () => import('./certification-levels').then((m) => m.CertificationLevelsPage) },
  {
    path: 'captcha',
    title: 'ZED | Captcha Settings',
    canActivate: [admin],
    loadComponent: () => import('./captcha-settings').then((m) => m.CaptchaSettingsPage),
  },
  // 2026-11-13: how agencies' certified professionals are verified (per portal, through the portal switch).
  {
    path: 'professional-verification',
    title: 'ZED | Professional Verification',
    canActivate: [admin],
    loadComponent: () => import('./professional-verification').then((m) => m.ProfessionalVerificationPage),
  },
  // 2026-11-15: the logos and colour themes of each portal and app (main portal; the API refuses the others).
  {
    path: 'branding',
    title: 'ZED | Branding',
    canActivate: [admin],
    loadComponent: () => import('./branding').then((m) => m.BrandingPage),
  },
  // 2026-12-04: the punch selfie face check of the ZED SA and ZED Consultant apps (main portal; the API refuses the others).
  {
    path: 'face-check',
    title: 'ZED | Face Check',
    canActivate: [admin],
    loadComponent: () => import('./face-check').then((m) => m.FaceCheckSettingsPage),
  },
  // 2026-11-15: each portal and app up or down (main portal; the API refuses the others).
  {
    path: 'maintenance',
    title: 'ZED | Maintenance mode',
    canActivate: [admin],
    loadComponent: () => import('./maintenance-mode').then((m) => m.MaintenanceModePage),
  },
  // New in V4: the CCAvenue account and the invoice switch (main portal; the API refuses the others).
  {
    path: 'payment-gateway',
    title: 'ZED | Payment Gateway and Invoices',
    canActivate: [admin],
    loadComponent: () => import('./payment-gateway').then((m) => m.PaymentGatewayPage),
  },
  {
    path: 'email',
    title: 'ZED | Email Settings',
    canActivate: [admin],
    loadComponent: () => import('./email-settings').then((m) => m.EmailSettingsPage),
  },
  {
    // 2026-11-21: the server's own log (Zed.Core.Logging), each portal's through the portal switch.
    path: 'server-logs',
    title: 'ZED | Server Logs',
    canActivate: [admin],
    loadComponent: () => import('./server-logs').then((m) => m.ServerLogsPage),
  },
  {
    path: 'email-templates',
    title: 'ZED | Email Templates',
    canActivate: [admin],
    loadComponent: () => import('./email-templates').then((m) => m.EmailTemplatesPage),
  },
  // 2026-12-03 (the product owner approved the Feedback module): the units' step feedback (main portal only). 2026-12-09: its forms;
  // no tickets; a Master Admin or Dashboard Admin given Feedback sees the answers only (the menu's check).
  {
    path: 'feedback',
    title: 'ZED | Feedback',
    canActivate: [staffMenuGuard('/staff/settings/feedback')],
    loadComponent: () => import('../feedback/admin-feedback').then((m) => m.AdminFeedbackPage),
  },
  // 2026-12-03 (the product owner approved the Ratings module): leaderboard, weights and measures, allotment use, the Admin's stars (main).
  {
    path: 'ratings',
    title: 'ZED | Ratings',
    canActivate: [staffMenuGuard('/staff/settings/ratings')],   // 2026-12-09: and a Master Admin / Dashboard Admin given it (view only)
    loadComponent: () => import('../ratings/admin-ratings').then((m) => m.AdminRatingsPage),
  },
  {
    path: 'texts',
    title: 'ZED | Texts',
    canActivate: [admin],
    loadComponent: () => import('./texts').then((m) => m.TextsPage),
  },
  {
    path: 'app-forms',
    title: 'ZED | App Forms',
    canActivate: [admin],
    loadComponent: () => import('./app-forms').then((m) => m.AppFormsPage),
  },
  // 2026-11-17 (approved): the checklists ticked before a final submit / quality check, and the observation reasons.
  {
    path: 'submission-checklists',
    title: 'ZED | Submission Checklists',
    canActivate: [admin],
    loadComponent: () => import('./submission-checklists').then((m) => m.SubmissionChecklistsPage),
  },
  {
    path: 'observation-reasons',
    title: 'ZED | Observation Reasons',
    canActivate: [admin],
    loadComponent: () => import('./observation-reasons').then((m) => m.ObservationReasonsPage),
  },
  // 2026-11-19 (approved): the reasons an agency picks when it rejects a unit allotted to it (main and surveillance).
  {
    path: 'rejection-reasons',
    title: 'ZED | Rejection Reasons',
    canActivate: [admin],
    loadComponent: () => import('./rejection-reasons').then((m) => m.RejectionReasonsPage),
  },
  // 2026-12-16 (the user: "The rejection region can be configured in admin login."): the unit's reasons to reject a handholding milestone.
  {
    path: 'milestone-rejection-reasons',
    title: 'ZED | Milestone Rejection Reasons',
    canActivate: [admin],
    loadComponent: () => import('./milestone-rejection-reasons').then((m) => m.MilestoneRejectionReasonsPage),
  },
  // 2026-12-17 (approved design docs/designs/case-study.html): what the handholding case study shows and who can open it (main only).
  {
    path: 'case-study',
    title: 'ZED | Case Study Settings',
    canActivate: [admin],
    loadComponent: () => import('./case-study-settings').then((m) => m.CaseStudySettingsPage),
  },
  // 2026-12-05 (after the Master Admin audit): the records that need attention, and the test record tick (main portal; the API refuses the others).
  { path: 'data-health', title: 'ZED | Data health', canActivate: [admin], loadComponent: () => import('./data-health').then((m) => m.DataHealthPage) },
  // 2026-11-18: turnaround times per status and between statuses (per portal, through the portal switch).
  { path: 'tat', title: 'ZED | TAT', canActivate: [admin], loadComponent: () => import('./tat').then((m) => m.TatPage) },
  // 2026-12-03 (the product owner: "keep in admin"): the incentive statuses' TAT per scheme, set by the Admin.
  { path: 'tat/incentives', title: 'ZED | Incentive TAT', canActivate: [admin], data: { tat: 'incentives' }, loadComponent: () => import('./tat').then((m) => m.TatPage) },
  // 2026-12-09 (approved Financial dashboard): its modules, labels, amounts, cards and charts, unit and default period (main portal).
  {
    path: 'financial-dashboard',
    title: 'ZED | Financial dashboard settings',
    canActivate: [admin],
    loadComponent: () => import('./financial-dashboard').then((m) => m.FinancialDashboardSettingsPage),
  },
  // New in V4: the site tour sections of the site assessor app and the photos each needs.
  {
    path: 'site-tour-sections',
    title: 'ZED | Site Tour Sections',
    canActivate: [admin],
    loadComponent: () => import('./site-tour-sections').then((m) => m.SiteTourSectionsPage),
  },
  {
    path: 'esg-checklist',
    title: 'ZED | ESG Checklist',
    canActivate: [admin],
    loadComponent: () => import('./esg-checklist').then((m) => m.EsgChecklistPage),
  },
  {
    path: 'api-integrations',
    title: 'ZED | API Integrations',
    canActivate: [admin],
    loadComponent: () => import('./api-integrations').then((m) => m.ApiIntegrationsPage),
  },
];
