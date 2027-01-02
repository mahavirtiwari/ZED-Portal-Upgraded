import { Route, Routes, UrlMatcher } from '@angular/router';
import { authGuard } from '@zed/shared';
import { STAFF_ROLE_IDS, StaffRole as R } from './staff/staff-menu';
import { staffMenuGuard, staffScreenGuard } from './staff/assessment/assessment-shared';
import { STAFF_UNKNOWN_ROUTE, staffDashboardGuard, staffHomeRedirect, unknownAddressRedirect } from './staff/staff-home.guard';
import { subUserScreenGuard } from './staff/sub-user-screens';
import { ASSESSMENT_LEGACY_REDIRECTS, ASSESSMENT_ROUTES } from './staff/assessment/assessment.routes';
import { VERIFY_ROUTES } from './verify/verify.routes';
import { SITE_REVIEW_LEGACY_REDIRECTS, SITE_REVIEW_ROUTES } from './staff/site-review/site-review.routes';
import { MSME_SCHEME_ROUTES, PUBLIC_INCENTIVE_ROUTES, SCHEME_LEGACY_REDIRECTS } from './msme/schemes/schemes.routes';
import { MILESTONE_LEGACY_REDIRECTS, MILESTONE_ROUTES } from './staff/consultancy/milestones/milestones.routes';
import { PORTAL_SYSTEM } from './portal-system';
import { PORTAL_LABELS } from './portal-labels';
import { reportGuard } from './report/report.api';

/** MSME role id (Users.RoleId 5, "Ulb" in the legacy enum). */
const MSME = 5;

/** Staff "View Profile" of a unit (all three systems; replaces the legacy Msme/Profile/{zedId} page). */
const STAFF_MSME_PROFILE: Route = {
  path: 'msme-profile/:zedId',
  title: 'ZED | MSME Profile',
  canActivate: [staffScreenGuard([R.MasterAdmin, R.SuperAdmin, R.Ministry, R.CitizenFeedback, R.QC, R.Agency, R.DesktopAssessor])],
  loadComponent: () => import('./staff/msme-profile/msme-profile').then((m) => m.StaffMsmeProfilePage),
};

// The roles of each screen's API (the server's StaffRoles), so a typed address opens only for those who can use it.
// 2026-11-21 (Assessor UI audit): a menu screen also checks its menu entries on this portal (sub-roles, kinds of agency), so the
// address opens only for the logins the menu gives it; the pages opened from links (details) keep the role check only.
const REPORTS = staffScreenGuard([R.SuperAdmin, R.CitizenFeedback, R.Ministry, R.Agency, R.StateCoordinator], [], [], '/staff/reports');
// 2026-12-24 (Master Admin audit): the list opened empty by its address for a role this portal's menu has no entry for (its API refuses them).
const REGISTERED_MSME = staffMenuGuard('/staff/registered-msme');
const HISTORY = staffScreenGuard([R.MasterAdmin, R.SuperAdmin, R.CitizenFeedback, R.QC]);
const NEFT = staffScreenGuard([R.StateCoordinator]);
const FINANCIAL_ASSISTANCE = staffScreenGuard([R.MasterAdmin, R.Agency, R.DesktopAssessor]);
const FINANCIAL_ASSISTANCE_LIST = staffScreenGuard([R.MasterAdmin, R.Agency, R.DesktopAssessor], [], [], '/staff/financial-assistance');
const FINANCIAL_SUPPORT = staffScreenGuard([R.SuperAdmin, R.CitizenFeedback]);
const MONITORING = staffScreenGuard([R.MasterAdmin, R.Agency], [], [], '/staff/monitoring');
const SA_ALLOTMENT = staffScreenGuard([R.Agency], [], [], '/staff/sa-allotment');
const REMOTE_ASSESSMENTS = staffScreenGuard([R.DesktopAssessor]);

/**
 * 2026-11-15: the reports as pages (assessment, surveillance, handholding milestone), full screen with Print and Download PDF.
 * Staff open a record they may see (all three portals); main also the MSME's own; any portal a signed link from an app.
 */
const REPORT_PAGE = () => import('./report/report-page').then((m) => m.ReportPageView);
/** 2026-12-17: the handholding case study (before the report routes: /…/report/case-study/… is not a report kind). */
const CASE_STUDY_PAGE = () => import('./case-study/case-study-page').then((m) => m.CaseStudyPage);
const STAFF_REPORT_ROUTES: Routes = [
  { path: 'staff/report/case-study/preview', title: 'ZED | Case study', canActivate: [reportGuard('staff')], loadComponent: CASE_STUDY_PAGE, data: { preview: true } },
  { path: 'staff/report/case-study/:level/:zedId', title: 'ZED | Case study', canActivate: [reportGuard('staff')], loadComponent: CASE_STUDY_PAGE },
  { path: 'staff/report/:kind/:level/:zedId', title: 'ZED | Report', canActivate: [reportGuard('staff')], loadComponent: REPORT_PAGE },
  { path: 'report/link', title: 'ZED | Report', loadComponent: REPORT_PAGE },
];

/** Main's staff screens (children of `staff`). */
/** The incentives page of a type of the old menu (?type= / ?incentiveType=): its group, a state's list for a state name. */
function incentivesOfType(type: unknown): string {
  const t = typeof type === 'string' ? type.trim() : '';
  const fixed: Record<string, string> = { '': 'ministry', COMMON: 'ministry', OTHER: 'others', FINANCIAL: 'financial' };
  const group = fixed[t.toUpperCase()];
  return group ? `/staff/incentives/${group}` : `/staff/incentives/state?state=${encodeURIComponent(t.toUpperCase())}`;
}

/** 2026-11-21: the clean refusal of a screen a sub-user was not given (staff/sub-user-screens.ts). */
const NO_ACCESS_ROUTE = { path: 'no-access', title: 'ZED | No access', loadComponent: () => import('./staff/sub-user-screens').then((m) => m.NoAccessPage) };

/**
 * 2026-12-03 (approved Ratings module): the login's own rating card and the supervisor's stars for its team, on every portal (the logins
 * their menu entries are for; the API checks again).
 */
const RATINGS_ROUTES: Routes = [
  {
    path: 'ratings/me',
    title: 'ZED | My rating',
    canActivate: [staffMenuGuard('/staff/ratings/me')],
    loadComponent: () => import('./staff/ratings/my-rating').then((m) => m.MyRatingPage),
  },
  {
    path: 'ratings/team',
    title: 'ZED | Rate my team',
    canActivate: [staffMenuGuard('/staff/ratings/team')],
    loadComponent: () => import('./staff/ratings/team-ratings').then((m) => m.TeamRatingsPage),
  },
];

const MAIN_STAFF_CHILDREN: Routes = [
  // The NEFT Admin's Technology Upgradation rows (2026-11-07): the Consultancy portal's TU page, its API reached through the switch.
  {
    path: 'consultancy/technology/verification/:zedId/:level',
    title: 'ZED | Technology Upgradation',
    loadComponent: () => import('./staff/consultancy/technology/tu-verification').then((m) => m.TuVerificationPage),
  },
  // 2026-12-02 (the user, assessor login: "please show there profile which assessor ID"): My profile, every staff login (read-only).
  { path: 'profile', title: 'ZED | My Profile', loadComponent: () => import('./staff/profile/staff-profile').then((m) => m.StaffProfilePage) },
  // New in V4: the documents and videos the Admin gave to this account type (Admin → Documents/Videos).
  { path: 'documents', title: 'ZED | Documents', loadComponent: () => import('./staff/staff-documents').then((m) => m.StaffRoleDocumentsPage) },
  // V4: an MSME's pledge certificate (the API checks that the user may see one of its records).
  { path: 'pledge-certificate/:zedId', title: 'ZED | Pledge Certificate', loadComponent: () => import('./msme/pledge/pledge-certificate').then((m) => m.StaffPledgePage) },
  {
    path: '',
    pathMatch: 'full',
    title: 'ZED | Home',
    canActivate: [staffHomeRedirect],
    loadComponent: () => import('./staff/staff-home').then((m) => m.StaffHomePage),
  },
  { path: 'dashboard', title: 'ZED | Dashboard', canActivate: [staffDashboardGuard], loadComponent: () => import('./staff/dashboard/staff-dashboard').then((m) => m.StaffDashboardPage) },
  // 2026-11-14: the Admin's hub of every screen (the staff home page, without the landing redirect).
  { path: 'administration', title: 'ZED | All settings', loadComponent: () => import('./staff/staff-home').then((m) => m.StaffHomePage) },
  { path: 'registered-msme', title: 'ZED | Registered MSME', canActivate: [REGISTERED_MSME], loadComponent: () => import('./staff/dashboard/registered-msme').then((m) => m.RegisteredMsmePage) },
  {
    path: 'failed-transactions',
    title: 'ZED | Failed Transactions',
    loadComponent: () => import('./staff/dashboard/failed-transactions').then((m) => m.FailedTransactionsPage),
  },
  {
    path: 'payments-received',
    title: 'ZED | Payment Received',
    loadComponent: () => import('./staff/dashboard/payments-received').then((m) => m.PaymentsReceivedPage),
  },
  {
    path: 'financial-support',
    title: 'ZED | Financial Support',
    canActivate: [FINANCIAL_SUPPORT],
    loadComponent: () => import('./staff/dashboard/financial-support').then((m) => m.FinancialSupportPage),
  },
  { path: 'reports', title: 'ZED | Reports', canActivate: [REPORTS], loadComponent: () => import('./staff/reports/reports').then((m) => m.ReportsPage) },
  { path: 'history', title: 'ZED | ZED ID History', canActivate: [HISTORY], loadComponent: () => import('./staff/history/zed-history').then((m) => m.ZedHistoryPage) },
  // 2026-12-03 (approved TAT dashboard): the turnaround times of every module (the logins its menu entries are for; the API checks again).
  {
    path: 'tat-dashboard',
    title: 'ZED | TAT Dashboard',
    canActivate: [staffMenuGuard('/staff/tat-dashboard')],
    loadComponent: () => import('./staff/tat-dashboard/tat-dashboard').then((m) => m.TatDashboardPage),
  },
  // 2026-12-09 (approved Financial dashboard): fee subsidies, reimbursements and incentives module by module (the logins its menu entries
  // are for; the API checks again).
  {
    path: 'financial-dashboard',
    title: 'ZED | Financial Dashboard',
    canActivate: [staffMenuGuard('/staff/financial-dashboard')],
    loadComponent: () => import('./staff/financial-dashboard/financial-dashboard').then((m) => m.FinancialDashboardPage),
  },
  // 2026-12-05 (agency audit, approved): the agency's own open cases against the TAT (the menu's agencies; the API checks again).
  {
    path: 'agency-tat',
    title: 'ZED | My cases against TAT',
    canActivate: [staffMenuGuard('/staff/agency-tat')],
    loadComponent: () => import('./staff/agency-tat/agency-tat').then((m) => m.AgencyTatPage),
  },
  // 2026-12-03 (approved MIS module): the scorecard, Admin → MIS Targets and an owner's My Targets (the menu's logins; the API checks again).
  {
    path: 'mis-dashboard',
    title: 'ZED | MIS Dashboard',
    canActivate: [staffMenuGuard('/staff/mis-dashboard')],
    loadComponent: () => import('./staff/mis/mis-dashboard').then((m) => m.MisDashboardPage),
  },
  {
    path: 'mis-targets',
    title: 'ZED | MIS Targets',
    canActivate: [staffMenuGuard('/staff/mis-targets')],
    loadComponent: () => import('./staff/mis/mis-targets').then((m) => m.MisTargetsPage),
  },
  {
    path: 'mis-my-targets',
    title: 'ZED | My Targets',
    canActivate: [staffMenuGuard('/staff/mis-my-targets')],
    loadComponent: () => import('./staff/mis/mis-my-targets').then((m) => m.MisMyTargetsPage),
  },
  ...RATINGS_ROUTES,
  { path: 'users', loadChildren: () => import('./staff/users/users.routes').then((m) => m.USERS_ROUTES) },
  { path: 'masters', loadChildren: () => import('./staff/masters/masters.routes').then((m) => m.MASTERS_ROUTES) },
  ...ASSESSMENT_ROUTES,
  ...SITE_REVIEW_ROUTES,
  { path: 'questionnaire', loadChildren: () => import('./staff/questionnaire/questionnaire.routes').then((m) => m.QUESTIONNAIRE_ROUTES) },
  { path: 'fees', loadChildren: () => import('./staff/fees/fees.routes').then((m) => m.FEES_ROUTES) },
  // 2026-11-18 (approved design "Expenditure monitoring"): the Expenditure tab and the agencies' monthly invoices.
  { path: 'expenditure', loadChildren: () => import('./staff/expenditure/expenditure.routes').then((m) => m.EXPENDITURE_ROUTES) },
  { path: 'settings', loadChildren: () => import('./staff/settings/settings.routes').then((m) => m.SETTINGS_ROUTES) },
  { path: 'user-management', loadChildren: () => import('./staff/user-management/user-management.routes').then((m) => m.USER_MANAGEMENT_ROUTES) },
  { path: 'sub-users', loadChildren: () => import('./staff/user-management/user-management.routes').then((m) => m.SUB_USERS_ROUTES) },
  // 2026-11-16: the ZED team's quality observations (Master Admin, operation admins, agencies). 2026-12-14: assessors and consultants
  // too (the observations on their own work, read only).
  {
    path: 'quality-observations',
    title: 'ZED | Quality Observations',
    canActivate: [authGuard('/staff', [R.MasterAdmin, R.Agency, R.DesktopAssessor])],
    loadComponent: () => import('./staff/quality/quality-observations-page').then((m) => m.QualityObservationsPage),
  },
  { path: 'remote', loadChildren: () => import('./staff/remote/remote.routes').then((m) => m.REMOTE_ROUTES) },
  {
    path: 'neft/new',
    title: 'ZED | NEFT New Transactions',
    canActivate: [NEFT],
    data: { list: 'new' },
    loadComponent: () => import('./staff/neft/neft-transactions').then((m) => m.NeftTransactionsPage),
  },
  {
    path: 'neft/approved',
    title: 'ZED | NEFT Approved Transactions',
    canActivate: [NEFT],
    data: { list: 'approved' },
    loadComponent: () => import('./staff/neft/neft-transactions').then((m) => m.NeftTransactionsPage),
  },
  {
    path: 'neft/rejected',
    title: 'ZED | NEFT Rejected Transactions',
    canActivate: [NEFT],
    data: { list: 'rejected' },
    loadComponent: () => import('./staff/neft/neft-transactions').then((m) => m.NeftTransactionsPage),
  },
  {
    path: 'financial-assistance',
    title: 'ZED | Financial Assistance',
    canActivate: [FINANCIAL_ASSISTANCE_LIST],
    loadComponent: () => import('./staff/schemes/fa-submissions').then((m) => m.FaSubmissionsPage),
  },
  {
    path: 'financial-assistance/:zedId',
    title: 'ZED | Financial Assistance',
    canActivate: [FINANCIAL_ASSISTANCE],
    loadComponent: () => import('./staff/schemes/fa-verification').then((m) => m.FaVerificationPage),
  },
  {
    path: 'incentives/submissions',
    title: 'ZED | Incentive Submissions',
    canActivate: [staffScreenGuard([R.SuperAdmin])],
    loadComponent: () => import('./staff/schemes/incentive-submissions').then((m) => m.IncentiveSubmissionsPage),
  },
  {
    path: 'incentives/upload',
    title: 'ZED | Upload API Incentives',
    canActivate: [staffScreenGuard([R.MasterAdmin])],
    loadComponent: () => import('./staff/schemes/incentive-upload').then((m) => m.IncentiveUploadPage),
  },
  // One page per group of the Incentives menu; the old ?type= (the type of the legacy menu) opens its group.
  { path: 'incentives', pathMatch: 'full', redirectTo: ({ queryParams }) => incentivesOfType(queryParams['type']) },
  // 2026-11-24: the incentives dashboard, the Incentives Master Admin's home (before :group, which would take the name).
  {
    path: 'incentives/dashboard',
    title: 'ZED | Incentives Dashboard',
    // 2026-11-27 (UI review): the logins its menu entry is for (the Incentives Master Admin and the incentive verification agencies).
    canActivate: [staffMenuGuard('/staff/incentives/dashboard')],
    loadComponent: () => import('./staff/incentives-dashboard/incentives-dashboard').then((m) => m.IncentivesDashboardPage),
  },
  // New in V4: the cards of "My Incentives" on the MSME dashboard (before :group, which would take the name).
  // 2026-12-13 (Admin audit follow-up): the Admin's only, as its API and the neighbouring incentive pages.
  { path: 'incentives/dashboard-cards', title: 'ZED | Main Dashboard Cards', canActivate: [staffScreenGuard([R.Admin])], loadComponent: () => import('./staff/schemes/dashboard-cards').then((m) => m.DashboardCardsPage) },
  // 2026-11-20: the incentive schemes' verification (Master Admin, agency, assessor).
  { path: 'schemes-verify', loadChildren: () => import('./staff/scheme-verification/scheme-verification.routes').then((m) => m.SCHEME_VERIFICATION_ROUTES) },
  // 2026-11-20 (phase 2): onsite verification — the Master Admin's onsite agencies, the onsite agency's onsite allotment and QC.
  { path: 'scheme-onsite', loadChildren: () => import('./staff/scheme-onsite/scheme-onsite.routes').then((m) => m.SCHEME_ONSITE_ROUTES) },
  // 2026-11-20 (the product owner): the Master Admin's Incentive Verification Agencies (desktop and onsite).
  { path: 'scheme-agencies', canActivate: [staffMenuGuard('/staff/scheme-agencies')], loadChildren: () => import('./staff/scheme-onsite/scheme-onsite.routes').then((m) => m.SCHEME_AGENCY_ROUTES) },
  // 2026-11-20: Admin → Incentive Schemes (before 'incentives/:group', which would catch it).
  { path: 'incentives/schemes', loadChildren: () => import('./staff/incentives-admin/incentives-admin.routes').then((m) => m.INCENTIVES_ADMIN_ROUTES) },
  { path: 'incentives/:group', title: 'ZED | Incentives', canActivate: [staffScreenGuard([R.Admin])], loadComponent: () => import('./staff/schemes/incentive-master').then((m) => m.IncentiveMasterPage) },
  {
    path: 'incentives/:group/new',
    title: 'ZED | Create New Incentive',
    canActivate: [staffScreenGuard([R.Admin])],
    loadComponent: () => import('./staff/schemes/incentive-form').then((m) => m.IncentiveFormPage),
  },
  {
    path: 'incentives/:group/:id/edit',
    title: 'ZED | Edit Incentive',
    canActivate: [staffScreenGuard([R.Admin])],
    loadComponent: () => import('./staff/schemes/incentive-form').then((m) => m.IncentiveFormPage),
  },
  {
    path: 'change-password',
    title: 'ZED | Change Password',
    data: { loginUrl: '/login' },
    loadComponent: () => import('./msme/change-password/change-password').then((m) => m.ChangePasswordPage),
  },
  { path: 'monitoring', title: 'ZED | Assessment Monitoring', canActivate: [MONITORING], loadComponent: () => import('./staff/monitoring/monitoring').then((m) => m.MonitoringPage) },
  { path: 'sa-allotment', title: 'ZED | SA Allotment', canActivate: [SA_ALLOTMENT], loadComponent: () => import('./staff/site-assessment/sa-allotment').then((m) => m.SaAllotmentPage) },
  {
    path: 'remote-assessments',
    title: 'ZED | Remote Assessments',
    canActivate: [REMOTE_ASSESSMENTS],
    loadComponent: () => import('./staff/site-assessment/remote-assessments').then((m) => m.RemoteAssessmentsPage),
  },
  STAFF_MSME_PROFILE,
  // 2026-11-19: last, an address under /staff that is no screen here opens the user's home (it fell through to /msme/login).
  // 2026-11-21: a sub-user's screen it was not given (subUserScreenGuard).
  NO_ACCESS_ROUTE,
  STAFF_UNKNOWN_ROUTE,
];

/** Main (ZEDCS) routes: the MSME portal, the staff screens and the old MVC addresses. */
// 2026-12-03 (approved MIS module): the MIS dashboard as a printable page (Download PDF = the browser's "Save as PDF"; nothing stored).
// 2026-12-06: on the Consultancy portal too (its Master Admin's MIS dashboard).
const MIS_REPORT_ROUTE: Route = {
  path: 'staff/mis-report',
  title: 'ZED | MIS Report',
  canActivate: [staffMenuGuard('/staff/mis-dashboard')],
  loadComponent: () => import('./staff/mis/mis-report').then((m) => m.MisReportPage),
};

const MAIN_ROUTES: Routes = [
  { path: '', pathMatch: 'full', redirectTo: 'msme/login' },

  // Public MSME pages
  { path: 'msme/login', title: 'ZED | Login', loadComponent: () => import('./msme/login/login').then((m) => m.LoginPage) },
  { path: 'msme/register', title: 'ZED | Registration', loadComponent: () => import('./msme/register/register').then((m) => m.RegisterPage) },
  { path: 'contact', title: 'ZED | Contact', loadComponent: () => import('./msme/public-layout/public-layout').then((m) => m.PublicContactPage) },
  {
    path: 'msme/reset-password',
    title: 'ZED | Change Password',
    loadComponent: () => import('./msme/reset-password/reset-password').then((m) => m.ResetPasswordPage),
  },

  // Udyami Bharat portal hand-over (old MVC address, query applicationNo & token).
  {
    path: 'Msme/ZedDashboard',
    title: 'ZED | Udyami Bharat',
    loadComponent: () => import('./msme/udyami-signin/udyami-signin').then((m) => m.UdyamiSignInPage),
  },
  ...PUBLIC_INCENTIVE_ROUTES,
  { path: 'privacy-policy', title: 'ZED | Privacy Policy', loadComponent: () => import('./public/privacy-policy').then((m) => m.PrivacyPolicyPage) },
  // 2027-01-02 (rule 108): the public counters (closed until the Admin opens them) and the Admin's preview of them.
  { path: 'zed-in-numbers', title: 'ZED | ZED in numbers', loadComponent: () => import('./public/counters/zed-in-numbers').then((m) => m.ZedInNumbersPage) },
  {
    path: 'staff/public-website/counters-preview',
    title: 'ZED | ZED in numbers',
    canActivate: [authGuard('/staff', [R.Admin])],
    loadComponent: () => import('./public/counters/zed-in-numbers').then((m) => m.ZedInNumbersPage),
    data: { preview: true },
  },
  // 2027-01-02 (rule 101): the Admin's preview of the public page of the incentives given (incentives/submissions).
  {
    path: 'staff/public-website/incentives-given-preview',
    title: 'ZED | Incentives given',
    canActivate: [authGuard('/staff', [R.Admin])],
    loadComponent: () => import('./public/incentives-given/incentives-given').then((m) => m.IncentivesGivenPage),
    data: { preview: true },
  },
  // 2027-01-02 (rule 107): the public list of certified units (closed until the Admin opens it) and the Admin's preview of it.
  { path: 'certified-units', title: 'ZED | Certified units', loadComponent: () => import('./public/certified-list/certified-list').then((m) => m.CertifiedListPage) },
  {
    path: 'staff/public-website/certified-units-preview',
    title: 'ZED | Certified units',
    canActivate: [authGuard('/staff', [R.Admin])],
    loadComponent: () => import('./public/certified-list/certified-list').then((m) => m.CertifiedListPage),
    data: { preview: true },
  },
  // 2026-12-03 (Feedback module): the page of a feedback request mail's signed link (no sign-in).
  { path: 'feedback/answer', title: 'ZED | Your feedback', loadComponent: () => import('./public/feedback-answer').then((m) => m.FeedbackAnswerPage) },
  // 2026-12-05 (MIS owner e-mail links, 0141): the page of an owner's monthly signed link (no sign-in, no PIN).
  { path: 'mis/enter', title: 'ZED | MIS figures', loadComponent: () => import('./public/mis-enter').then((m) => m.MisEnterPage) },

  // The report pages (before the MSME and staff layouts: full screen, sign-in with the way back).
  { path: 'msme/report/case-study/:level', title: 'ZED | Case study', canActivate: [reportGuard('msme')], loadComponent: CASE_STUDY_PAGE },
  { path: 'msme/report/:kind/:level', title: 'ZED | Report', canActivate: [reportGuard('msme')], loadComponent: REPORT_PAGE },
  ...STAFF_REPORT_ROUTES,
  MIS_REPORT_ROUTE,

  // Signed-in MSME area
  {
    path: 'msme',
    canActivate: [authGuard('/msme/login', [MSME])],
    loadComponent: () => import('./msme/layout/msme-layout').then((m) => m.MsmeLayout),
    children: [
      { path: 'dashboard', title: 'ZED | Dashboard', loadComponent: () => import('./msme/dashboard/dashboard').then((m) => m.DashboardPage) },
      { path: 'profile', title: 'ZED | Profile', loadComponent: () => import('./msme/profile/profile').then((m) => m.ProfilePage) },
      { path: 'edit-history', title: 'ZED | Edit History', loadComponent: () => import('./msme/edit-history/edit-history').then((m) => m.EditHistoryPage) },
      { path: 'documents', title: 'ZED | My Documents', loadComponent: () => import('./msme/documents/documents').then((m) => m.DocumentsPage) },
      // V4: the pledge certificate as a page with DOWNLOAD PDF (drawn by the server when downloaded, never stored).
      { path: 'pledge-certificate', title: 'ZED | Pledge Certificate', loadComponent: () => import('./msme/pledge/pledge-certificate').then((m) => m.MsmePledgePage) },
      {
        path: 'certification/:certification',
        title: 'ZED | Certification',
        loadComponent: () => import('./msme/certification/certification-details').then((m) => m.CertificationDetailsPage),
      },
      {
        path: 'status/:certification',
        title: 'ZED | Status',
        loadComponent: () => import('./msme/certification/view-status').then((m) => m.ViewStatusPage),
      },
      {
        path: 'change-password',
        title: 'ZED | Change Password',
        loadComponent: () => import('./msme/change-password/change-password').then((m) => m.ChangePasswordPage),
      },
      {
        path: 'surveillance-payment/:certification',
        title: 'ZED | Surveillance Payment',
        loadComponent: () => import('./msme/payment/surveillance-payment').then((m) => m.SurveillancePaymentPage),
      },
      {
        path: 'payment/result',
        title: 'ZED | Payment',
        loadComponent: () => import('./msme/payment/payment-result').then((m) => m.PaymentResultPage),
      },
      {
        path: 'assessment/basic-info/:certification',
        title: 'ZED | Basic Information',
        loadComponent: () => import('./msme/assessment/assessment-report').then((m) => m.BasicInfoPage),
      },
      {
        path: 'assessment/non-conformances/:certification',
        title: 'ZED | Non-Conformances',
        loadComponent: () => import('./msme/assessment/assessment-report').then((m) => m.NonConformancesPage),
      },
      {
        // V4: ZED-X basic information, documents and final submit on the web (the MSME app has no ZED-X).
        path: 'entry/:certification',
        title: 'ZED | Basic Information & Documents',
        loadComponent: () => import('./msme/entry/entry-page').then((m) => m.EntryPage),
      },
      {
        path: 'site-assessment/:certification',
        title: 'ZED | Site Assessment',
        loadComponent: () => import('./msme/site-assessment/site-assessment').then((m) => m.SiteAssessmentPage),
      },
      { path: 'handholding', title: 'ZED | Handholding Support', loadComponent: () => import('./msme/handholding/handholding').then((m) => m.HandholdingPage) },
      // 2026-12-16 (the user): accept or reject a handholding milestone with the OTP mailed to the contact e-mail.
      {
        path: 'handholding/:certification/milestone/:milestone/:action',
        title: 'ZED | Handholding Milestone',
        loadComponent: () => import('./msme/handholding/milestone-decision').then((m) => m.MilestoneDecisionPage),
      },
      {
        path: 'handholding/:certification/payment',
        title: 'ZED | Handholding Payment',
        loadComponent: () => import('./msme/payment/consultancy-payment').then((m) => m.ConsultancyPaymentPage),
      },
      {
        path: 'payment/consultancy-result',
        title: 'ZED | Payment',
        loadComponent: () => import('./msme/payment/consultancy-result').then((m) => m.ConsultancyResultPage),
      },
      ...MSME_SCHEME_ROUTES,
      // 2026-11-20: the incentive schemes the Admin defines (Features/Incentives).
      { path: 'incentive-schemes', loadChildren: () => import('./msme/incentive-schemes/incentive-schemes.routes').then((m) => m.INCENTIVE_SCHEME_ROUTES) },
      { path: 'contact', title: 'ZED | Contact', loadComponent: () => import('./msme/contact/contact').then((m) => m.ContactPage) },
      // 2026-12-14 (the user: "Feedback tab is missing"): the menu's Feedback page.
      { path: 'feedback', title: 'ZED | Your feedback', loadComponent: () => import('./msme/feedback/feedback-page').then((m) => m.FeedbackPage) },
      { path: '', pathMatch: 'full', redirectTo: 'dashboard' },
    ],
  },

  // Staff, agencies and assessors
  { path: 'login', title: 'ZED | User Login', loadComponent: () => import('./staff/staff-login').then((m) => m.StaffLoginPage) },
  { path: 'forgot-password', title: 'ZED | Forgot Password', loadComponent: () => import('./staff/password-reset/staff-forgot-password').then((m) => m.StaffForgotPasswordPage) },
  { path: 'reset-password', title: 'ZED | Set a New Password', loadComponent: () => import('./staff/password-reset/staff-reset-password').then((m) => m.StaffResetPasswordPage) },
  {
    path: 'staff',
    canActivate: [authGuard('/login', STAFF_ROLE_IDS)],
    canActivateChild: [subUserScreenGuard],
    loadComponent: () => import('./staff/staff-layout').then((m) => m.StaffLayout),
    children: MAIN_STAFF_CHILDREN,
  },

  // Old MVC addresses that appear in e-mails already sent and in bookmarks.
  { path: 'Home', pathMatch: 'full', redirectTo: '' },
  { path: 'Home/Index', redirectTo: '' },
  { path: 'Home/PrivacyPolicy', redirectTo: 'privacy-policy' },
  // The old Home/Contact was public: the public page (signed-in MSMEs also have msme/contact in their menu).
  { path: 'Home/Contact', redirectTo: 'contact' },
  { path: 'User/Login', redirectTo: 'login' },
  { path: 'Monitoring/Index', redirectTo: 'staff/monitoring' },
  { path: 'Dashboard', pathMatch: 'full', redirectTo: 'staff/dashboard' },
  { path: 'Dashboard/Index', redirectTo: 'staff/dashboard' },
  { path: 'Dashboard/RegisteredMsme', redirectTo: 'staff/registered-msme' },
  { path: 'Dashboard/FailedTransactions', redirectTo: 'staff/failed-transactions' },
  { path: 'Dashboard/PaymentReceived', redirectTo: 'staff/payments-received' },
  { path: 'Dashboard/FinancialSupport', redirectTo: 'staff/financial-support' },
  { path: 'DynamicReports', pathMatch: 'full', redirectTo: 'staff/reports' },
  { path: 'DynamicReports/Index', redirectTo: 'staff/reports' },
  { path: 'Msme/History', redirectTo: 'staff/history' },
  { path: 'User/AssessmentAgencies', redirectTo: 'staff/users/agencies' },
  { path: 'User/BronzeAssessmentAgencies', redirectTo: 'staff/users/bronze-agencies' },
  { path: 'User/CertificationBodies', redirectTo: 'staff/users/agencies' },
  { path: 'User/AssessorList', redirectTo: 'staff/users/assessors' },
  { path: 'User/Assessors', redirectTo: 'staff/users/my-assessors' },
  { path: 'User/Assessor', redirectTo: 'staff/users/my-assessors' },
  { path: 'User/Assessor/:id', redirectTo: 'staff/users/assessors/:id' },
  { path: 'MyDocuments/Index', redirectTo: 'staff/masters/documents' },
  { path: 'Sector/List', redirectTo: 'staff/masters/sectors' },
  { path: 'Category/List', redirectTo: 'staff/masters/categories' },
  { path: 'Category/list', redirectTo: 'staff/masters/categories' },
  { path: 'Technology/List', redirectTo: 'staff/masters/technologies' },
  { path: 'Technology/list', redirectTo: 'staff/masters/technologies' },
  { path: 'Technology/Create', redirectTo: 'staff/masters/technologies/new' },
  { path: 'Technology/Create/:id', redirectTo: 'staff/masters/technologies/:id' },
  {
    path: 'Questionaire/Index',
    redirectTo: ({ queryParams }) => `/staff/masters/parameters/${encodeURIComponent(queryParams['SectionType'] ?? 'Bronze')}`,
  },
  { path: 'Assessment/SaAllotment', redirectTo: 'staff/sa-allotment' },
  { path: 'Assessment/RemoteAssessments', redirectTo: 'staff/remote-assessments' },
  { path: 'Msme/Login', redirectTo: 'msme/login' },
  { path: 'Msme/Register', redirectTo: 'msme/register' },
  { path: 'Msme/Dashboard', redirectTo: 'msme/dashboard' },
  { path: 'Msme/MyDocuments', redirectTo: 'msme/documents' },
  { path: 'Msme/ViewProfile', redirectTo: 'msme/profile' },
  { path: 'Msme/CertificationDetails/:certification', redirectTo: 'msme/certification/:certification' },
  { path: 'Msme/BasicInfo/:certification', redirectTo: 'msme/assessment/basic-info/:certification' },
  { path: 'Msme/NonConformances/:certification', redirectTo: 'msme/assessment/non-conformances/:certification' },
  { path: 'Msme/NonConformancesSa/:certification', redirectTo: 'msme/assessment/non-conformances/:certification' },
  { path: 'Msme/HandholdingSupport', redirectTo: 'msme/handholding' },
  { path: 'Msme/SiteAssessmentInfo/:certification', redirectTo: 'msme/site-assessment/:certification' },
  { path: 'Msme/ViewStatus', redirectTo: ({ queryParams }) => `/msme/status/${encodeURIComponent(queryParams['certification'] ?? '')}` },
  { path: 'SurveillancePay/Index/:certification', redirectTo: 'msme/surveillance-payment/:certification' },
  // Links of the legacy reset (?code=…) no longer work: the page explains and offers a new link; the code is dropped.
  // 2026-11-27 (permissions review): without a code it was the old portal's own Change Password page (signed in).
  { path: 'Msme/ChangePassword', redirectTo: ({ queryParams }) => (queryParams['code'] ? '/msme/reset-password' : '/msme/change-password') },

  { path: 'Neft/Index', redirectTo: 'staff/neft/new' },
  { path: 'Neft/NewTransactions', redirectTo: 'staff/neft/new' },
  { path: 'Neft/ApprovedTransactions', redirectTo: 'staff/neft/approved' },
  { path: 'Neft/RejectedTransactions', redirectTo: 'staff/neft/rejected' },
  { path: 'FinancialAssistance/Submissions', redirectTo: 'staff/financial-assistance' },
  {
    path: 'FinancialAssistance/Verification',
    redirectTo: ({ queryParams }) =>
      `/staff/financial-assistance/${encodeURIComponent(queryParams['zedId'] ?? '')}?certification=${encodeURIComponent(queryParams['Certification'] ?? '')}`,
  },
  { path: 'Incentive/Submissions', redirectTo: 'staff/incentives/submissions' },
  { path: 'Incentive/UploadIncentives', redirectTo: 'staff/incentives/upload' },
  { path: 'Incentive/Index', redirectTo: ({ queryParams }) => incentivesOfType(queryParams['incentiveType']) },
  ...ASSESSMENT_LEGACY_REDIRECTS,
  ...SITE_REVIEW_LEGACY_REDIRECTS,
  ...SCHEME_LEGACY_REDIRECTS,
  {
    path: 'Questionaire/Requirements',
    redirectTo: ({ queryParams }) =>
      `/staff/questionnaire/${encodeURIComponent(queryParams['sectionType'] ?? 'Bronze')}/${encodeURIComponent(queryParams['sid'] ?? '')}`,
  },
  { path: 'Assessment/PaymentDetails', redirectTo: 'staff/fees' },
  {
    path: 'Remote/Index',
    redirectTo: ({ queryParams }) =>
      `/staff/remote/${encodeURIComponent(queryParams['zedId'] ?? '')}/${encodeURIComponent(queryParams['Certification'] ?? '')}`,
  },

  { path: 'Msme/Profile/:zedId', redirectTo: 'staff/msme-profile/:zedId' },

  // Public certificate verification (QR codes) and old report links from e-mails.
  ...VERIFY_ROUTES,

  // 2026-11-19 (admin audit: /documents sent a signed-in Admin to /msme/login): staff go to the address under /staff (or their
  // home), an MSME to its dashboard, others to the MSME login as before.
  { path: '**', canActivate: [unknownAddressRedirect('/msme/login')], children: [] },
];

// ============================================================================================================
// Consultancy and Surveillance builds (PORTAL_SYSTEM). Staff-only portals: the root opens the staff login, no MSME
// pages are routed, and the old addresses under /Consultancy/... and /surveillance/... (the build's baseHref) redirect.
// ============================================================================================================

/** Screens of main reused unchanged (or with per-system switches inside) by both systems. */
const SYSTEM_COMMON_STAFF_CHILDREN: Routes = [
  // 2026-12-02 (the user, assessor login: "please show there profile which assessor ID"): My profile, every staff login (read-only).
  { path: 'profile', title: 'ZED | My Profile', loadComponent: () => import('./staff/profile/staff-profile').then((m) => m.StaffProfilePage) },
  {
    path: '',
    pathMatch: 'full',
    title: 'ZED | Home',
    canActivate: [staffHomeRedirect],
    loadComponent: () => import('./staff/staff-home').then((m) => m.StaffHomePage),
  },
  { path: 'dashboard', title: 'ZED | Dashboard', canActivate: [staffDashboardGuard], loadComponent: () => import('./staff/dashboard/staff-dashboard').then((m) => m.StaffDashboardPage) },
  // 2026-11-14: the Admin's hub of every screen (the staff home page, without the landing redirect).
  { path: 'administration', title: 'ZED | All settings', loadComponent: () => import('./staff/staff-home').then((m) => m.StaffHomePage) },
  { path: 'registered-msme', title: 'ZED | Registered MSME', canActivate: [REGISTERED_MSME], loadComponent: () => import('./staff/dashboard/registered-msme').then((m) => m.RegisteredMsmePage) },
  {
    path: 'failed-transactions',
    title: 'ZED | Failed Transactions',
    loadComponent: () => import('./staff/dashboard/failed-transactions').then((m) => m.FailedTransactionsPage),
  },
  {
    path: 'payments-received',
    title: 'ZED | Payment Received',
    loadComponent: () => import('./staff/dashboard/payments-received').then((m) => m.PaymentsReceivedPage),
  },
  { path: 'reports', title: 'ZED | Reports', canActivate: [REPORTS], loadComponent: () => import('./staff/reports/reports').then((m) => m.ReportsPage) },
  { path: 'history', title: 'ZED | Customer History', canActivate: [HISTORY], loadComponent: () => import('./staff/history/zed-history').then((m) => m.ZedHistoryPage) },
  // 2026-12-06 (the product owner): the Master Admin's TAT dashboard (its handholding cases; on Surveillance its surveillance cases) and
  // MIS dashboard (read only), when the Admin gave them.
  {
    path: 'tat-dashboard',
    title: 'ZED | TAT Dashboard',
    canActivate: [staffMenuGuard('/staff/tat-dashboard')],
    loadComponent: () => import('./staff/tat-dashboard/tat-dashboard').then((m) => m.TatDashboardPage),
  },
  {
    path: 'mis-dashboard',
    title: 'ZED | MIS Dashboard',
    canActivate: [staffMenuGuard('/staff/mis-dashboard')],
    loadComponent: () => import('./staff/mis/mis-dashboard').then((m) => m.MisDashboardPage),
  },
  // 2026-12-11 (approved design; the user: "Split the dashboard as per the roles and modules"): the Financial dashboard's Handholding /
  // Surveillance tab, when the Admin gave it to the Master Admin (the API keeps it to its tab).
  {
    path: 'financial-dashboard',
    title: 'ZED | Financial Dashboard',
    canActivate: [staffMenuGuard('/staff/financial-dashboard')],
    loadComponent: () => import('./staff/financial-dashboard/financial-dashboard').then((m) => m.FinancialDashboardPage),
  },
  // 2026-12-06 (the product owner, after the Consultant Organisation audit): the organisation's own milestones against the TAT; the same
  // day (Surveillance audit) the surveillance agency's own cases.
  {
    path: 'agency-tat',
    title: 'ZED | My cases against TAT',
    canActivate: [staffMenuGuard('/staff/agency-tat')],
    loadComponent: () => import('./staff/agency-tat/agency-tat').then((m) => m.AgencyTatPage),
  },
  ...RATINGS_ROUTES,
  { path: 'users', loadChildren: () => import('./staff/users/users.routes').then((m) => m.USERS_ROUTES) },
  { path: 'fees', loadChildren: () => import('./staff/fees/fees.routes').then((m) => m.FEES_ROUTES) },
  { path: 'settings', loadChildren: () => import('./staff/settings/settings.routes').then((m) => m.SETTINGS_ROUTES) },
  { path: 'user-management', loadChildren: () => import('./staff/user-management/user-management.routes').then((m) => m.USER_MANAGEMENT_ROUTES) },
  { path: 'sub-users', loadChildren: () => import('./staff/user-management/user-management.routes').then((m) => m.SUB_USERS_ROUTES) },
  // 2026-11-16: the ZED team's quality observations (Master Admin, operation admins, agencies). 2026-12-14: assessors and consultants
  // too (the observations on their own work, read only).
  {
    path: 'quality-observations',
    title: 'ZED | Quality Observations',
    canActivate: [authGuard('/staff', [R.MasterAdmin, R.Agency, R.DesktopAssessor])],
    loadComponent: () => import('./staff/quality/quality-observations-page').then((m) => m.QualityObservationsPage),
  },
  {
    path: 'change-password',
    title: 'ZED | Change Password',
    data: { loginUrl: '/login' },
    loadComponent: () => import('./msme/change-password/change-password').then((m) => m.ChangePasswordPage),
  },
  { path: 'monitoring', title: 'ZED | Monitoring', canActivate: [MONITORING], loadComponent: () => import('./staff/monitoring/monitoring').then((m) => m.MonitoringPage) },
  ...ASSESSMENT_ROUTES,
  ...SITE_REVIEW_ROUTES,
  STAFF_MSME_PROFILE,
];

/** Consultancy (handholding) staff screens. */
const CONSULTANCY_STAFF_CHILDREN: Routes = [
  ...SYSTEM_COMMON_STAFF_CHILDREN,
  // 2026-11-18 (approved design "Expenditure monitoring"): the Expenditure tab and the agencies' monthly invoices.
  { path: 'expenditure', loadChildren: () => import('./staff/expenditure/expenditure.routes').then((m) => m.EXPENDITURE_ROUTES) },
  // New in V4: the documents and videos the Admin gave to this account type (Admin → Documents/Videos).
  { path: 'documents', title: 'ZED | Documents', loadComponent: () => import('./staff/staff-documents').then((m) => m.StaffRoleDocumentsPage) },
  // No questionnaire here: ZED_CONSULTANT has no section tables (its live Questionaire pages failed too). The Admin's
  // old landing page and bookmarks open the dashboard instead.
  { path: 'masters/parameters', redirectTo: '/staff/dashboard' },
  { path: 'masters/parameters/:sectionType', redirectTo: '/staff/dashboard' },
  { path: 'masters', loadChildren: () => import('./staff/masters/masters.routes').then((m) => m.MASTERS_ROUTES) },
  {
    path: 'neft/new',
    title: 'ZED | NEFT New Transactions',
    canActivate: [NEFT],
    data: { list: 'new' },
    loadComponent: () => import('./staff/neft/neft-transactions').then((m) => m.NeftTransactionsPage),
  },
  {
    path: 'neft/approved',
    title: 'ZED | NEFT Approved Transactions',
    canActivate: [NEFT],
    data: { list: 'approved' },
    loadComponent: () => import('./staff/neft/neft-transactions').then((m) => m.NeftTransactionsPage),
  },
  // CO allotment and the consultants' Milestone 1-3 lists (site-assessment package; pages in staff/site-assessment).
  {
    path: 'site-assessment/co-allotment',
    title: 'ZED | Allot Consultancy',
    loadComponent: () => import('./staff/site-assessment/co-allotment').then((m) => m.CoAllotmentPage),
  },
  {
    path: 'site-assessment/milestones/:milestone',
    title: 'ZED | Milestone',
    loadComponent: () => import('./staff/site-assessment/remote-assessments').then((m) => m.RemoteAssessmentsPage),
  },
  // Milestone review page and Technology Upgradation (consultancy packages).
  ...MILESTONE_ROUTES,
  { path: 'consultancy/technology', loadChildren: () => import('./staff/consultancy/technology/technology.routes').then((m) => m.TECHNOLOGY_ROUTES) },
  // >>> Further Consultancy staff routes of other packages go here.
];

/** Surveillance staff screens. */
const SURVEILLANCE_STAFF_CHILDREN: Routes = [
  ...SYSTEM_COMMON_STAFF_CHILDREN,
  // 2026-11-08: the documents and videos the Admin gave to this account type (Admin on main → Documents/Videos, Surveillance tick).
  { path: 'documents', title: 'ZED | Documents', loadComponent: () => import('./staff/staff-documents').then((m) => m.StaffRoleDocumentsPage) },
  {
    path: 'financial-support',
    title: 'ZED | Financial Support',
    canActivate: [FINANCIAL_SUPPORT],
    loadComponent: () => import('./staff/dashboard/financial-support').then((m) => m.FinancialSupportPage),
  },
  { path: 'sa-allotment', title: 'ZED | Allot Surveillance', canActivate: [SA_ALLOTMENT], loadComponent: () => import('./staff/site-assessment/sa-allotment').then((m) => m.SaAllotmentPage) },
  {
    path: 'remote-assessments',
    title: 'ZED | Surveillance Assessments',
    canActivate: [REMOTE_ASSESSMENTS],
    loadComponent: () => import('./staff/site-assessment/remote-assessments').then((m) => m.RemoteAssessmentsPage),
  },
  { path: 'remote', loadChildren: () => import('./staff/remote/remote.routes').then((m) => m.REMOTE_ROUTES) },
  // >>> Further Surveillance staff routes of other packages go here.
];

/** Old MVC paths (lower-case) of the staff screens of these portals, and their new address. */
const SYSTEM_LEGACY_PATHS: Record<string, string> = {
  '': '/login',
  home: '/login',
  'home/index': '/login',
  'user/login': '/login',
  'user/logout': '/login',
  'user/index': '/login',
  'user/changepassword': '/staff/change-password',
  dashboard: '/staff/dashboard',
  'dashboard/index': '/staff/dashboard',
  'dashboard/registeredmsme': '/staff/registered-msme',
  'dashboard/failedtransactions': '/staff/failed-transactions',
  'dashboard/paymentreceived': '/staff/payments-received',
  'dashboard/financialsupport': '/staff/financial-support',
  dynamicreports: '/staff/reports',
  'dynamicreports/index': '/staff/reports',
  'monitoring/index': '/staff/monitoring',
  'assessment/allot': '/staff/assessment/allot',
  'assessment/completed': '/staff/assessment/completed',
  'assessment/rejected': '/staff/assessment/rejected',
  'assessment/daallotment': '/staff/assessment/da-allotment',
  'assessment/daverification': '/staff/assessment/da-verification',
  'assessment/nonconfirmances': '/staff/assessment/non-conformances',
  'assessment/paymentdetails': '/staff/fees',
  'user/assessors': '/staff/users/my-assessors',
  'neft/index': '/staff/neft/new',
  'neft/newtransactions': '/staff/neft/new',
  'neft/approvedtransactions': '/staff/neft/approved',
  'mydocuments/index': '/staff/masters/documents',
  'sector/list': '/staff/masters/sectors',
  ...(PORTAL_SYSTEM === 'consultancy'
    ? {
        'user/assessmentagencies': '/staff/users/agencies',
        'user/certificationbodies': '/staff/users/agencies',
        'user/assessorlist': '/staff/users/assessors',
        'user/assessor': '/staff/users/my-assessors',
        'assessment/saallotment': '/staff/site-assessment/co-allotment',
        'assessment/remoteassessments': '/staff/site-assessment/milestones/1',
        'assessment/remoteassessments/1': '/staff/site-assessment/milestones/1',
        'assessment/remoteassessments/2': '/staff/site-assessment/milestones/2',
        'assessment/remoteassessments/3': '/staff/site-assessment/milestones/3',
        'financialassistance/submissions': '/staff/consultancy/technology',
      }
    : {
        'user/assessmentagencies': '/staff/users/surveillance-agencies',
        'user/certificationbodies': '/staff/users/surveillance-agencies',
        'user/assessorlist': '/staff/users/surveillance-assessors',
        'user/assessor': '/staff/users/surveillance-assessors',
        'assessment/saallotment': '/staff/sa-allotment',
        'assessment/remoteassessments': '/staff/remote-assessments',
      }),
};

/** The system's own folder name as the first segment (/consultancy/... when the browser's case differs from baseHref). */
const SYSTEM_FOLDER = PORTAL_SYSTEM === 'consultancy' ? 'consultancy' : 'surveillance';

/**
 * Matches an old address case-insensitively (IIS was case-insensitive): optionally prefixed by the system folder,
 * then one of SYSTEM_LEGACY_PATHS, or Msme/Profile/{zedId}.
 */
export function systemLegacyTarget(segments: string[]): string | null {
  const parts = segments[0]?.toLowerCase() === SYSTEM_FOLDER ? segments.slice(1) : segments;
  const key = parts.join('/').toLowerCase();
  if (key in SYSTEM_LEGACY_PATHS) return SYSTEM_LEGACY_PATHS[key];
  if (parts.length === 3 && parts[0].toLowerCase() === 'msme' && parts[1].toLowerCase() === 'profile') return `/staff/msme-profile/${encodeURIComponent(parts[2])}`;
  return null;
}

const legacyMatcher: UrlMatcher = (segments) =>
  segments.length > 0 && systemLegacyTarget(segments.map((s) => s.path)) !== null ? { consumed: segments } : null;

/** Surveillance: old addresses with query parameters (site review and the remote assessment page). */
const SURVEILLANCE_LEGACY_REDIRECTS: Routes = [
  ...SITE_REVIEW_LEGACY_REDIRECTS,
  {
    path: 'Remote/Index',
    redirectTo: ({ queryParams }) =>
      `/staff/remote/${encodeURIComponent(queryParams['zedId'] ?? '')}/${encodeURIComponent(queryParams['Certification'] ?? '')}`,
  },
];

const SYSTEM_ROUTES: Routes = [
  { path: '', pathMatch: 'full', redirectTo: 'login' },
  { path: 'login', title: PORTAL_LABELS.loginTitle, loadComponent: () => import('./staff/staff-login').then((m) => m.StaffLoginPage) },
  { path: 'forgot-password', title: PORTAL_LABELS.loginTitle.replace('User Login', 'Forgot Password'), loadComponent: () => import('./staff/password-reset/staff-forgot-password').then((m) => m.StaffForgotPasswordPage) },
  { path: 'reset-password', title: PORTAL_LABELS.loginTitle.replace('User Login', 'Set a New Password'), loadComponent: () => import('./staff/password-reset/staff-reset-password').then((m) => m.StaffResetPasswordPage) },
  ...STAFF_REPORT_ROUTES,
  // 2026-12-06: the Consultancy and (Surveillance audit) Surveillance Master Admin's MIS dashboard as a printable page.
  MIS_REPORT_ROUTE,
  {
    path: 'staff',
    canActivate: [authGuard('/login', STAFF_ROLE_IDS)],
    canActivateChild: [subUserScreenGuard],
    loadComponent: () => import('./staff/staff-layout').then((m) => m.StaffLayout),
    children: [...(PORTAL_SYSTEM === 'consultancy' ? CONSULTANCY_STAFF_CHILDREN : SURVEILLANCE_STAFF_CHILDREN), NO_ACCESS_ROUTE, STAFF_UNKNOWN_ROUTE],
  },
  // Old addresses with query parameters (links in mails and lists).
  ...ASSESSMENT_LEGACY_REDIRECTS.filter((r) => r.path === 'Assessment/DaDetails'),
  ...(PORTAL_SYSTEM === 'consultancy' ? MILESTONE_LEGACY_REDIRECTS : SURVEILLANCE_LEGACY_REDIRECTS),
  { matcher: legacyMatcher, redirectTo: ({ url }) => systemLegacyTarget(url.map((s) => s.path)) ?? '/login' },
  { path: '**', canActivate: [unknownAddressRedirect('/login')], children: [] },
];

/** The routes of this build (see portal-system.ts). */
export const routes: Routes = PORTAL_SYSTEM === 'main' ? MAIN_ROUTES : SYSTEM_ROUTES;
