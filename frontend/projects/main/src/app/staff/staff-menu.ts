import { InjectionToken } from '@angular/core';
import { PORTAL_SYSTEM, PortalSystem } from '../portal-system';
import { INCENTIVE_OFFICER, LABELS } from '../portal-labels';
import { INCENTIVE_GROUPS, groupText } from './schemes/incentives.api';
import { allLevels, isLegacyLevel, levelName } from '../msme/shared/levels';
import { t } from '../content/page-text';

/** Users.RoleId values of the staff roles (legacy UserRoleEnum). */
export const StaffRole = {
  Admin: 1,
  Agency: 2,
  DesktopAssessor: 3,
  StateCoordinator: 6,
  MasterAdmin: 7,
  Ministry: 8,
  SuperAdmin: 10,
  CitizenFeedback: 11,
  QC: 17,
} as const;

export const STAFF_ROLE_IDS: number[] = Object.values(StaffRole);

export type SubRole = 'DesktopVerification' | 'SiteVerification' | 'FinancialVerification' | typeof TAT_DASHBOARD_SUB_ROLE
  | typeof MIS_DASHBOARD_SUB_ROLE | typeof MIS_EDIT_SUB_ROLE | typeof MIS_OWNER_SUB_ROLE | typeof FEEDBACK_VIEW_SUB_ROLE | typeof RATINGS_VIEW_SUB_ROLE
  | typeof FINANCIAL_DASHBOARD_SUB_ROLE | typeof INCENTIVES_DASHBOARD_SUB_ROLE;

/**
 * 2026-12-03 (approved TAT dashboard): the pseudo sub-role of a Master Admin or an Incentives Master Admin the Admin gave the TAT
 * dashboard (User Management; TatDashboardAccess.SubRole), and of its Operation Admins given the screen.
 */
export const TAT_DASHBOARD_SUB_ROLE = 'TatDashboard';

/**
 * 2026-12-09 (approved Financial dashboard): the pseudo sub-role of a Master Admin or an Incentives Master Admin the Admin gave the
 * Financial dashboard (User Management; FinancialDashboardAccess.SubRole), and of its Operation Admins given the screen.
 */
export const FINANCIAL_DASHBOARD_SUB_ROLE = 'FinancialDashboard';
export const FINANCIAL_DASHBOARD_ROUTE = '/staff/financial-dashboard';

/**
 * 2026-12-03 (approved MIS module): the pseudo sub-roles of the sign-in (MisAccess): a Master Admin or an Incentives Master Admin the
 * Admin gave the MIS dashboard / the editing of its targets (and its Operation Admins given the screen), and an owner of indicators
 * with a portal login ("My Targets", whatever its role; never an Operation Admin).
 */
export const MIS_DASHBOARD_SUB_ROLE = 'MisDashboard';
/** 2026-12-12 (approved Dashboards panel): a Ministry login's / an MSME DFO's Incentives dashboard (DashboardTypeAccess.IncentivesSubRole). */
export const INCENTIVES_DASHBOARD_SUB_ROLE = 'IncentivesDashboard';
export const MIS_EDIT_SUB_ROLE = 'MisEdit';
export const MIS_OWNER_SUB_ROLE = 'MisOwner';
export const MIS_MY_TARGETS_ROUTE = '/staff/mis-my-targets';

/**
 * 2026-12-09 (the user: "Feedback and rating is missing" in User Management's Dashboards ticks): the pseudo sub-roles of a Master
 * Admin the Admin gave Feedback (the units' answers, view only) or Ratings (leaderboard, cards and comments, view only), and of its
 * Operation Admins given the screen (FeedbackViewAccess). The forms, settings, weights and allotment stay the Admin's.
 */
export const FEEDBACK_VIEW_SUB_ROLE = 'FeedbackView';
export const RATINGS_VIEW_SUB_ROLE = 'RatingsView';

/**
 * 2026-11-20 (incentive schemes, phase 2): the pseudo sub-role of an onsite verification agency (Users.AgencyKind 'SchemeOnsite'),
 * its sub-users and its assessors, added at sign-in (IncentiveAgencies.OnsiteSubRole). They see only the entries for `onsite`.
 */
export const ONSITE_SUB_ROLE = 'SchemeOnsite';

/**
 * 2026-11-20 (the product owner): the pseudo sub-role of a desktop verification agency (Users.AgencyKind 'SchemeDesktop'), its
 * sub-users and its assessors, added at sign-in (IncentiveAgencies.DesktopSubRole). They see only the entries for `desktop`.
 */
export const DESKTOP_SCHEME_SUB_ROLE = 'SchemeDesktop';

/**
 * 2026-11-24 (approved design): the pseudo sub-role of an Incentives Master Admin (a Master Admin with Users.ScreenAccess 'incentives')
 * and its Operation Admins, added at sign-in (IncentivesAdmins.SubRole). They see only the entries for `incentives`.
 */
export const INCENTIVES_SUB_ROLE = 'IncentivesOnly';

/** 2026-12-03 (Ratings module): a rated login's own card; every sub-user may open it (the API's SubUserPermissions.AlwaysReadable). */
export const RATINGS_ME_ROUTE = '/staff/ratings/me';

/** The Incentives Master Admin's home: the incentives dashboard. */
export const INCENTIVES_DASHBOARD_ROUTE = '/staff/incentives/dashboard';

/**
 * The kind of agency an agency user (or an assessor, by its agency) is: an assessment agency, or an incentive verification agency
 * (desktop / onsite), from the sign-in's sub-roles. 2026-11-24: `incentives` is an Incentives Master Admin (not an agency kind; the
 * entries of the Master Admin's menu are for the Master Admin, `assessment`, unless they list it).
 */
export type AgencyKind = 'assessment' | 'desktop' | 'onsite' | 'incentives';

export function agencyKindOf(subRoles: readonly string[]): AgencyKind {
  return subRoles.includes(ONSITE_SUB_ROLE) ? 'onsite' : subRoles.includes(DESKTOP_SCHEME_SUB_ROLE) ? 'desktop'
    : subRoles.includes(INCENTIVES_SUB_ROLE) ? 'incentives' : 'assessment';
}

/** An Incentives Master Admin or one of its Operation Admins. */
export function isIncentivesAdmin(user: { roleId: number; subRoles?: readonly string[] | null } | null | undefined): boolean {
  return !!user && user.roleId === StaffRole.MasterAdmin && (user.subRoles ?? []).includes(INCENTIVES_SUB_ROLE);
}

export interface StaffMenuItem {
  label: string;
  /** Route in this app once the screen is migrated. */
  route?: string;
  /** Address on the old portal until then (relative to legacyPortalUrl). */
  legacyPath?: string;
  /** Query parameters of `route` (e.g. the incentive type). */
  queryParams?: Record<string, string>;
  roles: number[];
  /** All of these sub-roles are required (UserHelper.CheckSubRole). */
  subRoles?: SubRole[];
  /** At least one of these sub-roles is required. */
  anySubRole?: SubRole[];
  /** Shown only to a user whose screens (permissionRoutes) do not include this route (2026-11-07). */
  onlyWithout?: string;
  /**
   * Drop-down this entry belongs to in the menu bar (the old layout grouped the long menus the same way, e.g.
   * MasterAdmin's "Assessment"); the drop-down stands where its first entry is. Inside a `menu`, it is a heading.
   */
  group?: string;
  /**
   * V4: the menu bar's drop-down for this entry when the role has many screens (e.g. the Admin's "Master"): the
   * entry's `group`, if any, becomes a heading inside it.
   */
  menu?: string;
  /**
   * 2026-11-08: a placeholder the menu expands into one entry per certification level (Administration → Certification
   * Levels, api/public/levels/all, disabled levels too): `{level}` in the label and route is the level's name and code.
   */
  perLevel?: boolean;
  /**
   * 2026-11-20: the kinds of agency (and their assessors) the entry is for ({@link agencyKindOf}); without it, the assessment
   * agencies only. The incentive verification agencies (desktop, onsite) see only the entries listing their kind.
   */
  agencyKinds?: readonly AgencyKind[];
  /**
   * 2026-11-27 (the product owner: "finish old ones only"): shown only while the login has old Technology Upgradation applications to
   * finish (api/staff/consultancy/tu/open, OldTuApplications); new ones go through the incentive scheme.
   */
  whileOldTu?: true;
}

/** A heading (or none) inside a drop-down, with its links. */
export interface StaffMenuSection {
  heading: string | null;
  items: StaffMenuItem[];
}

/** A menu bar entry: a link, or a drop-down of links (in sections under headings). */
export type StaffMenuEntry = { item: StaffMenuItem } | { group: string; items: StaffMenuItem[]; sections: StaffMenuSection[] };

/**
 * Folds the entries of each menu (or group) into one drop-down, keeping the menu order; inside a menu, the entries of a
 * group are under its heading. A drop-down with a single entry is a plain link (e.g. a sub-user given one screen).
 */
export function menuEntries(items: readonly StaffMenuItem[]): StaffMenuEntry[] {
  const entries: StaffMenuEntry[] = [];
  const dropDowns = new Map<string, { group: string; items: StaffMenuItem[]; sections: StaffMenuSection[] }>();
  for (const item of items) {
    const name = item.menu ?? item.group;
    if (!name) {
      entries.push({ item });
      continue;
    }
    let entry = dropDowns.get(name);
    if (!entry) {
      entry = { group: name, items: [], sections: [] };
      dropDowns.set(name, entry);
      entries.push(entry);
    }
    entry.items.push(item);
    const heading = item.menu ? (item.group ?? null) : null;
    let section = entry.sections.find((x) => x.heading === heading);
    if (!section) {
      section = { heading, items: [] };
      entry.sections.push(section);
    }
    section.items.push(item);
  }
  return entries.map((e) => ('group' in e && e.items.length === 1 ? { item: e.items[0] } : e));
}

const R = StaffRole;

/** 2026-12-12 (approved Dashboards panel): the TAT dashboard of an agency (its team or own cases) or an assessor (its own), and an agency's payouts, on Consultancy and Surveillance. */
const PEOPLE_DASHBOARDS: StaffMenuItem[] = [
  { label: 'TAT Dashboard', route: '/staff/tat-dashboard', roles: [R.Agency, R.DesktopAssessor], subRoles: [TAT_DASHBOARD_SUB_ROLE], group: 'Dashboards' },
  { label: 'Financial Dashboard', route: FINANCIAL_DASHBOARD_ROUTE, roles: [R.Agency], subRoles: [FINANCIAL_DASHBOARD_SUB_ROLE], group: 'Dashboards' },
];
const ALL_KINDS: readonly AgencyKind[] = ['assessment', 'desktop', 'onsite'];
/** 2026-11-26: every login kind, the Incentives Master Admin too (Documents: each kind has its own audience). */
const EVERY_KIND: readonly AgencyKind[] = ['assessment', 'desktop', 'onsite', 'incentives'];
const ASSESSMENT_ONLY: readonly AgencyKind[] = ['assessment'];
/** 2026-11-24: the Master Admin's entries the Incentives Master Admin has too (now only Operation Admins). */
const WITH_INCENTIVES: readonly AgencyKind[] = ['assessment', 'incentives'];
/**
 * 2026-11-25 (the product owner: "shift the old from certification/handholding master admin to incentive master admin"): the
 * incentive screens are the Incentives Master Admin's only; the main Master Admin's Schemes menu is gone (the API refuses it too).
 */
const INCENTIVES_ONLY: readonly AgencyKind[] = ['incentives'];

/**
 * Main's staff menu per role, as in the role branches of Views/Shared/_Layout.cshtml. Screens are moved from
 * `legacyPath` to `route` as they are migrated (see docs/MIGRATION-PLAN.md, phase 4).
 */
export const MAIN_MENU: StaffMenuItem[] = [
  // 2026-12-09 (the user: "Please do the regrouping of the tabs"): the Dashboard Admin's menu in drop-downs, as the Admin's and the
  // Master Admin's: Dashboards ▾, Registered MSMEs, Finance ▾, Reports & Documents ▾. Each entry still follows the login's ticks (User Management →
  // Add Login, main:{key}; permissionRoutes); a drop-down with one entry is a plain link and one with none is not shown. Its home
  // (the dashboard, with its portal switch) is the first entry, so the bar has no separate Dashboard link while it is given.
  // TAT and MIS (2026-12-03, approved): a Dashboard Admin given the screen; "Edit targets" gives MIS Targets.
  // 2026-12-09 (the user: "Incentive dashboard is missing"): the Incentives dashboard (also the "Incentives" choice of the
  // dashboard's portal switch); Feedback / Ratings (view only).
  { label: 'Dashboard', route: '/staff/dashboard', roles: [R.SuperAdmin], menu: 'Dashboards', group: 'Dashboards' },
  { label: 'TAT Dashboard', route: '/staff/tat-dashboard', roles: [R.SuperAdmin], menu: 'Dashboards', group: 'Dashboards' },
  { label: 'Financial Dashboard', route: FINANCIAL_DASHBOARD_ROUTE, roles: [R.SuperAdmin], menu: 'Dashboards', group: 'Dashboards' },
  { label: 'MIS Dashboard', route: '/staff/mis-dashboard', roles: [R.SuperAdmin], menu: 'Dashboards', group: 'Dashboards' },
  { label: 'Incentives dashboard', route: INCENTIVES_DASHBOARD_ROUTE, roles: [R.SuperAdmin], menu: 'Dashboards', group: 'Dashboards' },
  { label: 'MIS Targets', route: '/staff/mis-targets', roles: [R.SuperAdmin], menu: 'Dashboards', group: 'Dashboards' },
  { label: 'My Targets', route: MIS_MY_TARGETS_ROUTE, roles: [R.SuperAdmin], subRoles: [MIS_OWNER_SUB_ROLE], menu: 'Dashboards', group: 'Dashboards' },
  { label: 'Feedback', route: '/staff/settings/feedback', roles: [R.SuperAdmin], menu: 'Dashboards', group: 'Feedback and ratings' },
  { label: 'Ratings', route: '/staff/settings/ratings', roles: [R.SuperAdmin], menu: 'Dashboards', group: 'Feedback and ratings' },
  { label: 'Registered MSMEs', legacyPath: '/Dashboard/RegisteredMsme', route: '/staff/registered-msme', roles: [R.SuperAdmin] },
  // New in V4: the dashboard logins' customer (ZED ID) history across the three systems.
  // Customer History is reached from Registered MSMEs (each ZED ID links to its history), 2026-10-27.
  // A Dashboard Admin given History without Registered MSMEs (2026-11-07) still needs a way in; the menu shows it only then.
  { label: 'Customer History', route: '/staff/history', roles: [R.SuperAdmin], onlyWithout: '/staff/registered-msme' },
  { label: 'Failed Transactions', legacyPath: '/Dashboard/FailedTransactions', route: '/staff/failed-transactions', roles: [R.SuperAdmin], menu: 'Finance' },
  { label: 'Financial Support', legacyPath: '/Dashboard/FinancialSupport', route: '/staff/financial-support', roles: [R.SuperAdmin], menu: 'Finance' },
  { label: 'Incentive Submissions', legacyPath: '/Incentive/Submissions', route: '/staff/incentives/submissions', roles: [R.SuperAdmin], menu: 'Finance' },
  { label: 'Reports', legacyPath: '/DynamicReports/Index', route: '/staff/reports', roles: [R.SuperAdmin], menu: 'Reports & Documents' },
  { label: 'Documents', route: '/staff/documents', roles: [R.SuperAdmin], menu: 'Reports & Documents' },
  // The other dashboard logins (Citizen Feedback, QC, Ministry) and the reports of agencies and coordinators, as before.
  { label: 'Registered MSMEs', legacyPath: '/Dashboard/RegisteredMsme', route: '/staff/registered-msme', roles: [R.CitizenFeedback, R.QC, R.Ministry] },
  { label: 'Financial Support', legacyPath: '/Dashboard/FinancialSupport', route: '/staff/financial-support', roles: [R.CitizenFeedback] },
  { label: 'Reports', legacyPath: '/DynamicReports/Index', route: '/staff/reports', roles: [R.CitizenFeedback, R.Ministry, R.StateCoordinator] },
  // 2026-12-09 (approved Financial dashboard): a Ministry login and an MSME DFO, their own states (the API keeps them to them).
  // 2026-12-11: with at least one tab ticked in User Management (the sign-in's sub-role).
  { label: 'Financial Dashboard', route: FINANCIAL_DASHBOARD_ROUTE, roles: [R.Ministry, R.StateCoordinator], subRoles: [FINANCIAL_DASHBOARD_SUB_ROLE] },
  // 2026-12-12 (approved Dashboards panel, User Management → Dashboards): their TAT, MIS and Incentives dashboards when the Admin ticked their type.
  { label: 'TAT Dashboard', route: '/staff/tat-dashboard', roles: [R.Ministry, R.StateCoordinator], subRoles: [TAT_DASHBOARD_SUB_ROLE] },
  { label: 'MIS Dashboard', route: '/staff/mis-dashboard', roles: [R.Ministry, R.StateCoordinator], subRoles: [MIS_DASHBOARD_SUB_ROLE] },
  { label: 'Incentives dashboard', route: INCENTIVES_DASHBOARD_ROUTE, roles: [R.Ministry, R.StateCoordinator], subRoles: [INCENTIVES_DASHBOARD_SUB_ROLE] },
  // 2026-12-08 (approved design docs/design/master-admin-menu-regroup-2026-12-08.html): the Master Admin of ZED Certification has
  // three drop-downs (Dashboards, Certification, Agencies & Assessors) and two links (Expenditure, Documents), nothing under "More";
  // the Incentives Master Admin's entries (INCENTIVES_ONLY) stay as they were.
  { label: 'Dashboard', route: '/staff/dashboard', roles: [R.MasterAdmin], menu: 'Dashboards', group: 'Dashboards' },
  { label: 'TAT Dashboard', route: '/staff/tat-dashboard', roles: [R.MasterAdmin], subRoles: [TAT_DASHBOARD_SUB_ROLE], menu: 'Dashboards', group: 'Dashboards' },
  { label: 'MIS Dashboard', route: '/staff/mis-dashboard', roles: [R.MasterAdmin], subRoles: [MIS_DASHBOARD_SUB_ROLE], menu: 'Dashboards', group: 'Dashboards' },
  { label: 'Financial Dashboard', route: FINANCIAL_DASHBOARD_ROUTE, roles: [R.MasterAdmin], subRoles: [FINANCIAL_DASHBOARD_SUB_ROLE], menu: 'Dashboards', group: 'Dashboards' },
  { label: 'MIS Targets', route: '/staff/mis-targets', roles: [R.MasterAdmin], subRoles: [MIS_EDIT_SUB_ROLE], menu: 'Dashboards', group: 'Dashboards' },
  { label: 'My Targets', route: MIS_MY_TARGETS_ROUTE, roles: [R.MasterAdmin], subRoles: [MIS_OWNER_SUB_ROLE], menu: 'Dashboards', group: 'Dashboards' },
  // 2026-12-09: the units' feedback and the ratings, view only, when the Admin gave them (User Management → Dashboards ticks).
  // 2026-12-11 (approved mock-up): the Incentives Master Admin's too; each sees only its own module's tab (the API scopes it).
  { label: 'Feedback', route: '/staff/settings/feedback', roles: [R.MasterAdmin], subRoles: [FEEDBACK_VIEW_SUB_ROLE], agencyKinds: WITH_INCENTIVES, menu: 'Dashboards', group: 'Feedback and ratings' },
  { label: 'Ratings', route: '/staff/settings/ratings', roles: [R.MasterAdmin], subRoles: [RATINGS_VIEW_SUB_ROLE], agencyKinds: WITH_INCENTIVES, menu: 'Dashboards', group: 'Feedback and ratings' },
  // An Operation Admin is rated (the Master Admin itself is not: onlyWithout; 2026-12-09: an Operation Admin given Ratings has its route).
  { label: 'My rating', route: RATINGS_ME_ROUTE, roles: [R.MasterAdmin], onlyWithout: '/staff/sub-users', menu: 'Dashboards', group: 'Dashboards' },
  { label: 'TAT Dashboard', route: '/staff/tat-dashboard', roles: [R.MasterAdmin], subRoles: [TAT_DASHBOARD_SUB_ROLE], agencyKinds: INCENTIVES_ONLY },
  // 2026-12-03 (approved MIS module): the scorecard of the goals' indicators. The Admin always (its Dashboards drop-down); a Dashboard Admin given the screen
  // (its Dashboards drop-down); a Master Admin or an Incentives Master Admin the Admin gave it (and its Operation Admins given the screen).
  { label: 'MIS Dashboard', route: '/staff/mis-dashboard', roles: [R.MasterAdmin], subRoles: [MIS_DASHBOARD_SUB_ROLE], agencyKinds: INCENTIVES_ONLY },
  // 2026-12-09 (approved Financial dashboard): its reimbursements and incentives only (the API keeps it to them).
  { label: 'Financial Dashboard', route: FINANCIAL_DASHBOARD_ROUTE, roles: [R.MasterAdmin], subRoles: [FINANCIAL_DASHBOARD_SUB_ROLE], agencyKinds: INCENTIVES_ONLY },
  // The goals, indicators, owners and targets: a Master Admin given it (the Admin's and the Dashboard Admin's are in Dashboards).
  { label: 'MIS Targets', route: '/staff/mis-targets', roles: [R.MasterAdmin], subRoles: [MIS_EDIT_SUB_ROLE], agencyKinds: INCENTIVES_ONLY },
  // An owner of indicators with a portal login: its own targets, values and notes.
  { label: 'My Targets', route: MIS_MY_TARGETS_ROUTE, roles: [R.StateCoordinator, R.Ministry], subRoles: [MIS_OWNER_SUB_ROLE], agencyKinds: WITH_INCENTIVES },
  { label: 'My Targets', route: MIS_MY_TARGETS_ROUTE, roles: [R.MasterAdmin], subRoles: [MIS_OWNER_SUB_ROLE], agencyKinds: INCENTIVES_ONLY },

  // Master admin: agencies, assessors and allocation
  // The live "Assessment" drop-down (Frontend/Shared/_Layout.cshtml, MasterAdmin), its labels and order; then the V4 additions.
  // Certification: the case work in the order a case moves, then the checks.
  { label: 'Payment Received', legacyPath: '/Dashboard/PaymentReceived', route: '/staff/payments-received', roles: [R.MasterAdmin], menu: 'Certification', group: 'Cases' },
  { label: 'Allot Assessment', legacyPath: '/Assessment/Allot', route: '/staff/assessment/allot', roles: [R.MasterAdmin], menu: 'Certification', group: 'Cases' },
  { label: 'Assessment Monitoring', legacyPath: '/Monitoring/Index', route: '/staff/monitoring', roles: [R.MasterAdmin], menu: 'Certification', group: 'Cases' },
  { label: 'Assessment Completed', legacyPath: '/Assessment/Completed', route: '/staff/assessment/completed', roles: [R.MasterAdmin], menu: 'Certification', group: 'Cases' },
  { label: 'Rejected Certification', legacyPath: '/Assessment/Rejected', route: '/staff/assessment/rejected', roles: [R.MasterAdmin], menu: 'Certification', group: 'Cases' },
  // 2026-11-16: the ZED team's quality observations (the Incentives Master Admin's and the agencies' entry is below).
  { label: 'Quality Observations', route: '/staff/quality-observations', roles: [R.MasterAdmin], menu: 'Certification', group: 'Checks' },
  // 2027-01-02 (rule 93, the user): the Master Admin's on the main portal too, as on the other two.
  { label: 'Failed Transactions', route: '/staff/failed-transactions', roles: [R.MasterAdmin], menu: 'Certification', group: 'Checks' },
  { label: 'ZED ID History', legacyPath: '/Msme/History', route: '/staff/history', roles: [R.MasterAdmin], menu: 'Certification', group: 'Checks' },
  // Agencies & Assessors: who does the work, and the logins the Master Admin looks after.
  { label: 'Assessment Agencies', legacyPath: '/User/AssessmentAgencies', route: '/staff/users/agencies', roles: [R.MasterAdmin], menu: 'Agencies & Assessors', group: 'Agencies' },
  { label: 'Agency Level Allocation', legacyPath: '/User/BronzeAssessmentAgencies', route: '/staff/users/bronze-agencies', roles: [R.MasterAdmin], menu: 'Agencies & Assessors', group: 'Agencies' },
  { label: 'Assessors', legacyPath: '/User/AssessorList', route: '/staff/users/assessors', roles: [R.MasterAdmin], menu: 'Agencies & Assessors', group: 'Agencies' },
  // New in V4: the owners' own logins (the Incentives Master Admin's entry is below).
  { label: 'Operation Admins', route: '/staff/sub-users', roles: [R.MasterAdmin], menu: 'Agencies & Assessors', group: 'Logins' },
  // One NEFT Admin for financial assistance and Technology Upgradation, assigned by the Master Admin (2026-11-07).
  { label: 'NEFT Admins', route: '/staff/users/neft-admins', roles: [R.MasterAdmin], menu: 'Agencies & Assessors', group: 'Logins' },
  { label: 'Password Reset Link', route: '/staff/users/password-reset', roles: [R.MasterAdmin], menu: 'Agencies & Assessors', group: 'Logins' },

  // Assessment workflow
  // 2026-12-14 (the user, agency login): Allotment next to Dashboard.
  { label: 'DA Allotment', legacyPath: '/Assessment/DaAllotment', route: '/staff/assessment/da-allotment', roles: [R.Agency], subRoles: ['DesktopVerification'], group: 'Allotment' },
  { label: 'SA Allotment', legacyPath: '/Assessment/SaAllotment', route: '/staff/sa-allotment', roles: [R.Agency], subRoles: ['SiteVerification'], group: 'Allotment' },
  { label: 'Monitoring', legacyPath: '/Monitoring/Index', route: '/staff/monitoring', roles: [R.Agency], anySubRole: ['SiteVerification', 'DesktopVerification'], group: 'Assessment' },
  // 2026-12-05 (agency audit, approved): its own open cases against the Admin's TAT (main only; surveillance left out).
  { label: 'My cases against TAT', route: '/staff/agency-tat', roles: [R.Agency], anySubRole: ['SiteVerification', 'DesktopVerification'], group: 'Assessment' },
  // 2026-12-12 (approved Dashboards panel): the TAT dashboard of an agency's team (or its own cases) and an assessor's or verification
  // officer's own cases; an assessment agency's own payouts on the Financial dashboard. When the Admin ticked their type.
  { label: 'TAT Dashboard', route: '/staff/tat-dashboard', roles: [R.Agency, R.DesktopAssessor], subRoles: [TAT_DASHBOARD_SUB_ROLE], agencyKinds: ALL_KINDS, group: 'Dashboards' },
  { label: 'Financial Dashboard', route: FINANCIAL_DASHBOARD_ROUTE, roles: [R.Agency], subRoles: [FINANCIAL_DASHBOARD_SUB_ROLE], group: 'Dashboards' },
  // 2026-11-26: an incentive verification agency's home too (the applications allotted to it).
  { label: 'Incentives Dashboard', route: INCENTIVES_DASHBOARD_ROUTE, roles: [R.MasterAdmin, R.Agency], agencyKinds: ['incentives', 'desktop', 'onsite'] },
  { label: 'Assessors', legacyPath: '/User/Assessors', route: '/staff/users/my-assessors', roles: [R.Agency] },
  // 2026-11-26: an incentive verification agency calls them its Verification Officers (the same page).
  { label: 'Verification Officers', route: '/staff/users/my-assessors', roles: [R.Agency], agencyKinds: ['desktop', 'onsite'] },
  { label: 'Desktop Verification', legacyPath: '/Assessment/DaVerification', route: '/staff/assessment/da-verification', roles: [R.DesktopAssessor], subRoles: ['DesktopVerification'] },
  { label: 'Non-Conformances', legacyPath: '/Assessment/NonConfirmances', route: '/staff/assessment/non-conformances', roles: [R.DesktopAssessor] },
  { label: 'Remote & Onsite', legacyPath: '/Assessment/RemoteAssessments', route: '/staff/remote-assessments', roles: [R.DesktopAssessor], subRoles: ['SiteVerification'] },
  { label: 'Completed', legacyPath: '/Assessment/Completed', route: '/staff/assessment/completed', roles: [R.DesktopAssessor] },
  { label: 'Completed', legacyPath: '/Assessment/Completed', route: '/staff/assessment/completed', roles: [R.Agency], anySubRole: ['SiteVerification', 'DesktopVerification'], group: 'Assessment' },
  { label: 'Rejected Certification', legacyPath: '/Assessment/Rejected', route: '/staff/assessment/rejected', roles: [R.DesktopAssessor] },
  { label: 'Rejected Certification', legacyPath: '/Assessment/Rejected', route: '/staff/assessment/rejected', roles: [R.Agency], anySubRole: ['SiteVerification', 'DesktopVerification'], group: 'Assessment' },

  // Schemes and finance
  // 2026-11-24: the Incentives Master Admin's home (its menu: this, the Schemes entries and its Operation Admins).
  { label: 'Financial Assistance', legacyPath: '/FinancialAssistance/Submissions', route: '/staff/financial-assistance', roles: [R.MasterAdmin], group: 'Schemes', agencyKinds: INCENTIVES_ONLY },
  { label: 'Financial Assistance', legacyPath: '/FinancialAssistance/Submissions', route: '/staff/financial-assistance', roles: [R.Agency, R.DesktopAssessor], subRoles: ['FinancialVerification'] },
  { label: 'Upload API Incentives', legacyPath: '/Incentive/UploadIncentives', route: '/staff/incentives/upload', roles: [R.MasterAdmin], group: 'Schemes', agencyKinds: INCENTIVES_ONLY },
  // 2026-11-20: the incentive schemes the Admin defines (verified like the assessment). 2026-11-20 (the product owner): desktop and
  // onsite are done by separate agencies the Master Admin adds (Incentive Verification Agencies, by state and district), never by the
  // assessment agencies: the desktop agency's allotment and QC, its assessors' verification; the onsite agency's onsite allotment and
  // final QC (its assessors verify in the app).
  { label: 'Scheme Applications', route: '/staff/schemes-verify/applications', roles: [R.MasterAdmin], group: 'Schemes', agencyKinds: INCENTIVES_ONLY },
  { label: 'Incentive Verification Agencies', route: '/staff/scheme-agencies', roles: [R.MasterAdmin], group: 'Schemes', agencyKinds: INCENTIVES_ONLY },
  // 2026-12-03 (approved TAT dashboard): the days per incentive status and the relations, per scheme (the Incentives Master Admin's own).
  { label: 'Scheme Allotment', route: '/staff/schemes-verify/allotment', roles: [R.Agency], group: 'Schemes', agencyKinds: ['desktop'] },
  { label: 'Scheme QC', route: '/staff/schemes-verify/qc', roles: [R.Agency], group: 'Schemes', agencyKinds: ['desktop'] },
  { label: 'Scheme Verification', route: '/staff/schemes-verify/verification', roles: [R.DesktopAssessor], agencyKinds: ['desktop'] },
  { label: 'Scheme Onsite Allotment', route: '/staff/scheme-onsite/allotment', roles: [R.Agency], group: 'Schemes', agencyKinds: ['onsite'] },
  { label: 'Scheme Onsite QC', route: '/staff/scheme-onsite/qc', roles: [R.Agency], group: 'Schemes', agencyKinds: ['onsite'] },
  { label: 'NEFT: New Transactions', legacyPath: '/Neft/NewTransactions', route: '/staff/neft/new', roles: [R.StateCoordinator] },
  { label: 'NEFT: Approved Transactions', legacyPath: '/Neft/ApprovedTransactions', route: '/staff/neft/approved', roles: [R.StateCoordinator] },
  { label: 'NEFT: Rejected Transactions', legacyPath: '/Neft/RejectedTransactions', route: '/staff/neft/rejected', roles: [R.StateCoordinator] },

  // Admin (main portal). 2026-12-08 (approved design docs/design/admin-menu-regroup-2026-12-08.html, the user: the tabs were
  // "confusing"): six drop-downs by what the Admin is doing, with headings; "All settings" is the "Find a screen" box at the right of
  // the bar (staff-layout; the tiles page stays and follows the same groups); "Master" and "Administration" are gone. Routes as before.
  // Dashboards: the dashboards, then the TAT settings (Certification / Handholding / Surveillance, then the incentives'), then the
  // units' feedback and the ratings.
  { label: 'Dashboard', route: '/staff/dashboard', roles: [R.Admin], menu: 'Dashboards', group: 'Dashboards' },
  { label: 'TAT Dashboard', route: '/staff/tat-dashboard', roles: [R.Admin], menu: 'Dashboards', group: 'Dashboards' },
  { label: 'MIS Dashboard', route: '/staff/mis-dashboard', roles: [R.Admin], menu: 'Dashboards', group: 'Dashboards' },
  { label: 'Financial Dashboard', route: FINANCIAL_DASHBOARD_ROUTE, roles: [R.Admin], menu: 'Dashboards', group: 'Dashboards' },
  // 2026-12-03 (approved MIS module): the MIS goals, indicators, owners and targets, the monthly snapshot and mail.
  { label: 'MIS Targets', route: '/staff/mis-targets', roles: [R.Admin], menu: 'Dashboards', group: 'Dashboards' },
  // An Admin that owns indicators: its own targets, values and notes.
  { label: 'My Targets', route: MIS_MY_TARGETS_ROUTE, roles: [R.Admin], subRoles: [MIS_OWNER_SUB_ROLE], menu: 'Dashboards', group: 'Dashboards' },
  // 2026-11-18 (approved design "Expenditure monitoring"): cases, payable, POs and invoices; the agencies' monthly invoices.
  { label: 'Expenditure', route: '/staff/expenditure', roles: [R.Admin], menu: 'Dashboards', group: 'Dashboards' },
  // 2026-12-05 (after the Master Admin audit): the records that need attention (main portal only).
  { label: 'Data health', route: '/staff/settings/data-health', roles: [R.Admin], menu: 'Dashboards', group: 'Dashboards' },
  // 2026-11-18: turnaround times per status and between statuses, per module (Certification / Handholding / Surveillance switch).
  { label: 'TAT (Turnaround Time)', route: '/staff/settings/tat', roles: [R.Admin], menu: 'Dashboards', group: 'TAT' },
  // 2026-12-03 ("keep in admin"): the incentive statuses' TAT per scheme (main portal's tables).
  { label: 'Incentive TAT', route: '/staff/settings/tat/incentives', roles: [R.Admin], menu: 'Dashboards', group: 'TAT' },
  // 2026-12-03 (the product owner approved the Feedback module): the units' step feedback and its forms (main only; 2026-12-09: no tickets).
  { label: 'Feedback', route: '/staff/settings/feedback', roles: [R.Admin], menu: 'Dashboards', group: 'Feedback and ratings' },
  // 2026-12-03 (the product owner approved the Ratings module): leaderboard, weights and measures, allotment use and the Admin's stars.
  { label: 'Ratings', route: '/staff/settings/ratings', roles: [R.Admin], menu: 'Dashboards', group: 'Feedback and ratings' },
  // Assessment: the levels and their questions, then the rules of the workflow.
  // New in V4: the certification levels' boxes (ZED-X included) and their certificate settings.
  { label: 'Certification Levels', route: '/staff/settings/levels', roles: [R.Admin], menu: 'Admin Assessment', group: 'Levels and questions' },
  // A questionnaire per level: Bronze, Silver, Gold, ZED-X (NIC sector-wise) and the levels the Admin adds (2026-11-08).
  {
    label: '{level}', legacyPath: '/Questionaire/Index?SectionType={level}', route: '/staff/masters/parameters/{level}', roles: [R.Admin],
    menu: 'Admin Assessment', group: 'Levels and questions', perLevel: true,
  },
  // New in V4: the ESG checklist of the MSME app's assessment (before, a fixed file).
  { label: 'ESG Checklist', route: '/staff/settings/esg-checklist', roles: [R.Admin], menu: 'Admin Assessment', group: 'Levels and questions' },
  { label: 'Sectors', legacyPath: '/Sector/List', route: '/staff/masters/sectors', roles: [R.Admin], menu: 'Admin Assessment', group: 'Levels and questions' },
  // 2026-11-17 (approved): what is ticked before a final submit / quality check, and the quality observation reasons (each portal's).
  { label: 'Submission Checklists', route: '/staff/settings/submission-checklists', roles: [R.Admin], menu: 'Admin Assessment', group: 'Workflow rules' },
  { label: 'Observation Reasons', route: '/staff/settings/observation-reasons', roles: [R.Admin], menu: 'Admin Assessment', group: 'Workflow rules' },
  // 2026-11-19 (approved): the reasons an agency picks when it rejects a unit allotted to it (each portal's, main and surveillance).
  { label: 'Rejection Reasons', route: '/staff/settings/rejection-reasons', roles: [R.Admin], menu: 'Admin Assessment', group: 'Workflow rules' },
  // 2026-12-16 (the user): the reasons a unit ticks when it rejects a handholding milestone (main portal only).
  { label: 'Milestone Rejection Reasons', route: '/staff/settings/milestone-rejection-reasons', roles: [R.Admin], menu: 'Admin Assessment', group: 'Workflow rules' },
  { label: 'Case Study Settings', route: '/staff/settings/case-study', roles: [R.Admin], menu: 'Admin Assessment', group: 'Workflow rules' },
  // New in V4: the site tour sections of the site assessor app (main and surveillance only).
  { label: 'Site Tour Sections', route: '/staff/settings/site-tour-sections', roles: [R.Admin], menu: 'Admin Assessment', group: 'Workflow rules' },
  { label: 'App Forms', route: '/staff/settings/app-forms', roles: [R.Admin], menu: 'Admin Assessment', group: 'Workflow rules' },
  // 2026-12-04: the punch selfie face check of the ZED SA and ZED Consultant apps (main portal only).
  { label: 'Face Check', route: '/staff/settings/face-check', roles: [R.Admin], menu: 'Admin Assessment', group: 'Workflow rules' },
  // Fees & Finance.
  { label: 'Payments', legacyPath: '/Assessment/PaymentDetails', route: '/staff/fees', roles: [R.Admin], menu: 'Fees & Finance' },
  // 2026-12-24: which states pay a share of the fee (Andhra Pradesh now), per level, for certification and handholding.
  { label: 'State Subsidies', route: '/staff/fees/state-subsidies', roles: [R.Admin], menu: 'Fees & Finance' },
  { label: 'Expenditure Rates', route: '/staff/fees/expenditure-rates', roles: [R.Admin], menu: 'Fees & Finance' },
  // 2026-12-09 (approved Financial dashboard): what it shows (modules, amounts, cards and charts, unit, default period).
  { label: 'Financial dashboard settings', route: '/staff/settings/financial-dashboard', roles: [R.Admin], menu: 'Fees & Finance' },
  // New in V4: the CCAvenue account and the invoice switch (main portal only: payments run there).
  { label: 'Payment Gateway and Invoices', route: '/staff/settings/payment-gateway', roles: [R.Admin], menu: 'Fees & Finance' },
  // New in V4: the regions of the additional subsidy.
  { label: 'Subsidy Regions', route: '/staff/masters/regions', roles: [R.Admin], menu: 'Fees & Finance' },
  // Incentives & TU.
  { label: 'Incentive Schemes', route: '/staff/incentives/schemes', roles: [R.Admin], menu: 'Incentives & TU', group: 'Incentives' },
  // The four groups of incentives (V4, as the LEAN portal; the old menu listed every type and each state).
  ...INCENTIVE_GROUPS.map((g) => ({
    label: g.label, legacyPath: '/Incentive/Index', route: `/staff/incentives/${g.key}`, roles: [R.Admin as number], menu: 'Incentives & TU', group: 'Incentives',
  })),
  // New in V4: "My Incentives" of the MSME dashboard (the built-in cards and the incentives put there).
  { label: 'Main Dashboard Cards', route: '/staff/incentives/dashboard-cards', roles: [R.Admin], menu: 'Incentives & TU', group: 'Incentives' },
  { label: 'Categories', legacyPath: '/Category/list', route: '/staff/masters/categories', roles: [R.Admin], menu: 'Incentives & TU', group: 'Technology Upgradation' },
  { label: 'Technologies', legacyPath: '/Technology/list', route: '/staff/masters/technologies', roles: [R.Admin], menu: 'Incentives & TU', group: 'Technology Upgradation' },
  // Content & Messages.
  { label: 'Texts', route: '/staff/settings/texts', roles: [R.Admin], menu: 'Content & Messages' },
  { label: 'Email Templates', route: '/staff/settings/email-templates', roles: [R.Admin], menu: 'Content & Messages' },
  // 2026-11-15: the logos and colour themes of each portal and app (main portal only).
  { label: 'Branding', route: '/staff/settings/branding', roles: [R.Admin], menu: 'Content & Messages' },
  { label: 'Documents/Videos', legacyPath: '/MyDocuments/Index', route: '/staff/masters/documents', roles: [R.Admin], menu: 'Content & Messages' },
  // New in V4: where "Contact ZED" goes (the ZED website's contact page).
  { label: 'Links', route: '/staff/settings/links', roles: [R.Admin], menu: 'Content & Messages' },
  // 2027-01-02 (rule 108): what people see without login: the public counters (main portal only).
  { label: 'Public website', route: '/staff/settings/public-website', roles: [R.Admin], menu: 'Content & Messages' },
  // Users & System. New in V4: the Admin's logins (Master Admin, Ministry, MSME DFO, dashboard).
  { label: 'User Management', route: '/staff/user-management', roles: [R.Admin], menu: 'Users & System', group: 'Users' },
  // 2026-11-13: how agencies' certified professionals are verified (per portal).
  { label: 'Professional Verification', route: '/staff/settings/professional-verification', roles: [R.Admin], menu: 'Users & System', group: 'Users' },
  { label: 'Email Settings', route: '/staff/settings/email', roles: [R.Admin], menu: 'Users & System', group: 'System' },
  { label: 'Captcha Settings', route: '/staff/settings/captcha', roles: [R.Admin], menu: 'Users & System', group: 'System' },
  // New in V4: the partners calling ZED's APIs, with a switch per partner and per API.
  { label: 'API Integrations', route: '/staff/settings/api-integrations', roles: [R.Admin], menu: 'Users & System', group: 'System' },
  // New in V4: the states and districts from the LG Directory.
  { label: 'LG Directory', route: '/staff/masters/lgd', roles: [R.Admin], menu: 'Users & System', group: 'System' },
  // 2026-11-15: each portal and app up or down (main portal only).
  { label: 'Maintenance mode', route: '/staff/settings/maintenance', roles: [R.Admin], menu: 'Users & System', group: 'System' },
  // 2026-11-21 (the user: "add logger"): the portal's warnings and errors, readable without access to the server.
  { label: 'Server Logs', route: '/staff/settings/server-logs', roles: [R.Admin], menu: 'Users & System', group: 'System' },
  // 2026-11-18 (approved design "Expenditure monitoring"): the Master Admin's (the Admin's is under Dashboards).
  { label: 'Expenditure', route: '/staff/expenditure', roles: [R.MasterAdmin] },
  { label: 'Expenditure', route: '/staff/expenditure/invoices', roles: [R.Agency] },
  // 2026-11-26 (the user: "put document section", "Observation is missing"): the Incentives Master Admin has both too (Admin
  // gives it its own documents; Quality Observations as it is). It signs in on the main portal only.
  // 2026-11-26 (the user: incentive agency "missing Documents section"): every kind of login, each with its own documents.
  // (The Dashboard Admin's is in its Reports & Documents drop-down, 2026-12-09.)
  { label: 'Documents', route: '/staff/documents', roles: [R.MasterAdmin, R.Agency, R.DesktopAssessor, R.StateCoordinator, R.Ministry, R.CitizenFeedback, R.QC], agencyKinds: EVERY_KIND },
  // New in V4: the owners' own logins (sub-users work as their owner on the screens it gives them).
  // 2026-11-16: the ZED team's quality observations, their dashboard and ranking; agencies reply there.
  // 2026-12-03 (approved Ratings module): the login's own monthly rating card, and the supervisor's stars for its team (the API checks
  // again: an agency, not its sub-users, rates its assessors / consultants / verification officers). An agency gets both in a Ratings
  // drop-down; a login with one of them a plain link.
  { label: 'My rating', route: RATINGS_ME_ROUTE, group: 'Ratings', roles: [R.Agency, R.DesktopAssessor], agencyKinds: ALL_KINDS },
  // An Operation Admin (a Master Admin's sub-user) is rated too; the Master Admin itself is not (no own screens: onlyWithout).
  { label: 'My rating', route: RATINGS_ME_ROUTE, group: 'Ratings', roles: [R.MasterAdmin], agencyKinds: INCENTIVES_ONLY, onlyWithout: '/staff/settings/ratings' },
  { label: 'Rate my team', route: '/staff/ratings/team', group: 'Ratings', roles: [R.Agency], agencyKinds: ALL_KINDS },
  // 2026-12-11 (approved mock-up): an agency's (itself and its team) and an assessor's (itself) feedback and ratings, when the Admin
  // switched its type on (User Management → Feedback and ratings); the units are not named.
  { label: 'Feedback', route: '/staff/settings/feedback', group: 'Ratings', roles: [R.Agency, R.DesktopAssessor], subRoles: [FEEDBACK_VIEW_SUB_ROLE], agencyKinds: ALL_KINDS },
  { label: 'Ratings', route: '/staff/settings/ratings', group: 'Ratings', roles: [R.Agency, R.DesktopAssessor], subRoles: [RATINGS_VIEW_SUB_ROLE], agencyKinds: ALL_KINDS },
  // 2026-12-14: assessors and consultants see the observations on their own work.
  { label: 'Quality Observations', route: '/staff/quality-observations', roles: [R.Agency, R.DesktopAssessor] },
  { label: 'Quality Observations', route: '/staff/quality-observations', roles: [R.MasterAdmin], agencyKinds: INCENTIVES_ONLY },
  { label: 'Operation Admins', route: '/staff/sub-users', roles: [R.MasterAdmin], agencyKinds: INCENTIVES_ONLY },
  { label: 'Sub-Users', route: '/staff/sub-users', roles: [R.Agency], agencyKinds: ALL_KINDS },
  // 2026-12-14 (the user, agency login): Reports last.
  { label: 'Reports', legacyPath: '/DynamicReports/Index', route: '/staff/reports', roles: [R.Agency] },
];

/**
 * Consultancy (handholding) menu: ZEDCS_CONSULTANCY Views/Shared/_Layout.cshtml and the role table of
 * docs/systems/CONSULTANCY-ANALYSIS.md 1.1. Agencies are Consultant Organisations, assessors Consultants.
 */
export const CONSULTANCY_MENU: StaffMenuItem[] = [
  // SuperAdmin's (and Ministry's) as in the live layout; MasterAdmin does not have them there.
  { label: 'Failed Transactions', route: '/staff/failed-transactions', roles: [R.SuperAdmin] },
  { label: 'Registered MSME', route: '/staff/registered-msme', roles: [R.SuperAdmin, R.Ministry] },
  { label: 'Reports', route: '/staff/reports', roles: [R.SuperAdmin, R.Ministry] },
  // Customer History: from Registered MSME for SuperAdmin; Citizen Feedback and QC have no list here, so they keep the item.
  { label: 'Customer History', route: '/staff/history', roles: [R.CitizenFeedback, R.QC] },

  // Admin: as the live layout; its Incentives drop-down is not ported (ZED_CONSULTANT incentives are not served here).
  // 2026-11-14 (approved frame A): every Admin screen as tiles in groups, with a search (the staff home page).
  { label: 'All settings', route: '/staff/administration', roles: [R.Admin] },
  { label: 'Documents/Videos', route: '/staff/masters/documents', roles: [R.Admin], menu: 'Master' },
  { label: 'Sectors', route: '/staff/masters/sectors', roles: [R.Admin], menu: 'Master' },
  { label: 'Payments', route: '/staff/fees', roles: [R.Admin], menu: 'Master' },
  // No Questionnaire: the live menu had it, but ZED_CONSULTANT has no section tables, so its pages failed.
  // New in V4: the Admin's logins (Master Admin, Ministry, MSME DFO, dashboard), a tab of its own, and the settings.
  { label: 'User Management', route: '/staff/user-management', roles: [R.Admin] },
  { label: 'Captcha Settings', route: '/staff/settings/captcha', roles: [R.Admin], menu: 'Administration' },
  { label: 'Email Settings', route: '/staff/settings/email', roles: [R.Admin], menu: 'Administration' },
  // 2026-11-13: how agencies' certified professionals are verified (per portal).
  { label: 'Professional Verification', route: '/staff/settings/professional-verification', roles: [R.Admin], menu: 'Administration' },
  { label: 'Email Templates', route: '/staff/settings/email-templates', roles: [R.Admin], menu: 'Administration' },
  // 2026-11-21 (the user: "add logger"): the portal's warnings and errors, readable without access to the server.
  { label: 'Server Logs', route: '/staff/settings/server-logs', roles: [R.Admin], menu: 'Administration' },
  { label: 'Texts', route: '/staff/settings/texts', roles: [R.Admin], menu: 'Administration' },
  { label: 'App Forms', route: '/staff/settings/app-forms', roles: [R.Admin], menu: 'Administration' },

  // 2026-12-08 (the user: "do the regrouping of consultancy master admin login also", as the main Master Admin's): three drop-downs
  // (Dashboards, Consultancy, Organisations & Consultants) and two links (Expenditure, Documents), nothing under "More". Routes as before.
  // Dashboards: the home, then the TAT and MIS dashboards the Admin gave it (2026-12-06, read only), and an Operation Admin's rating.
  { label: 'Dashboard', route: '/staff/dashboard', roles: [R.MasterAdmin], menu: 'Dashboards', group: 'Dashboards' },
  { label: 'TAT Dashboard', route: '/staff/tat-dashboard', roles: [R.MasterAdmin], subRoles: [TAT_DASHBOARD_SUB_ROLE], menu: 'Dashboards', group: 'Dashboards' },
  { label: 'MIS Dashboard', route: '/staff/mis-dashboard', roles: [R.MasterAdmin], subRoles: [MIS_DASHBOARD_SUB_ROLE], menu: 'Dashboards', group: 'Dashboards' },
  // 2026-12-11 (module tabs): the Financial dashboard's own tab (Handholding / Surveillance), when the Admin gave it.
  { label: 'Financial Dashboard', route: FINANCIAL_DASHBOARD_ROUTE, roles: [R.MasterAdmin], subRoles: [FINANCIAL_DASHBOARD_SUB_ROLE], menu: 'Dashboards', group: 'Dashboards' },
  // 2026-12-11 (approved mock-up): this portal's module's feedback and ratings, view only, when the Admin gave them.
  { label: 'Feedback', route: '/staff/settings/feedback', roles: [R.MasterAdmin], subRoles: [FEEDBACK_VIEW_SUB_ROLE], menu: 'Dashboards', group: 'Feedback and ratings' },
  { label: 'Ratings', route: '/staff/settings/ratings', roles: [R.MasterAdmin], subRoles: [RATINGS_VIEW_SUB_ROLE], menu: 'Dashboards', group: 'Feedback and ratings' },
  // An Operation Admin (a Master Admin's sub-user) is rated; the Master Admin itself is not (no own screens: onlyWithout).
  { label: 'My rating', route: RATINGS_ME_ROUTE, roles: [R.MasterAdmin], onlyWithout: '/staff/sub-users', menu: 'Dashboards', group: 'Dashboards' },
  // Consultancy: the case work in the order a case moves, then the checks.
  { label: 'Payment Received', route: '/staff/payments-received', roles: [R.MasterAdmin], menu: 'Consultancy', group: 'Cases' },
  { label: 'Allot Consultancy', route: '/staff/assessment/allot', roles: [R.MasterAdmin], menu: 'Consultancy', group: 'Cases' },
  { label: 'Consultancy Monitoring', route: '/staff/monitoring', roles: [R.MasterAdmin], menu: 'Consultancy', group: 'Cases' },
  { label: 'Consultancy Completed', route: '/staff/assessment/completed', roles: [R.MasterAdmin], menu: 'Consultancy', group: 'Cases' },
  // 2026-11-26 (the user: Technology Upgradation "moved to incentive admin"): new applications come as the incentive scheme
  // (Incentives Master Admin → Scheme Applications); 2026-11-27 ("finish old ones only"): shown only while old ones are open.
  { label: 'Old TU Applications', route: '/staff/consultancy/technology', roles: [R.MasterAdmin], whileOldTu: true, menu: 'Consultancy', group: 'Cases' },
  { label: 'Quality Observations', route: '/staff/quality-observations', roles: [R.MasterAdmin], menu: 'Consultancy', group: 'Checks' },
  // 2026-12-06 (Consultancy Master Admin audit): the page and its API serve the Master Admin here (the legacy filter "|SuperAdmin|MasterAdmin|").
  { label: 'Failed Transactions', route: '/staff/failed-transactions', roles: [R.MasterAdmin], menu: 'Consultancy', group: 'Checks' },
  // 2026-12-06 (Consultancy Master Admin audit): as the main Master Admin's (the API serves all three portals).
  { label: 'ZED ID History', route: '/staff/history', roles: [R.MasterAdmin], menu: 'Consultancy', group: 'Checks' },
  // Organisations & Consultants: who does the work, and the logins the Master Admin looks after.
  { label: 'Consultant Organisations', route: '/staff/users/agencies', roles: [R.MasterAdmin], menu: 'Organisations & Consultants', group: 'Organisations' },
  { label: 'Consultants', route: '/staff/users/assessors', roles: [R.MasterAdmin], menu: 'Organisations & Consultants', group: 'Organisations' },
  { label: 'Operation Admins', route: '/staff/sub-users', roles: [R.MasterAdmin], menu: 'Organisations & Consultants', group: 'Logins' },
  { label: 'Password Reset Link', route: '/staff/users/password-reset', roles: [R.MasterAdmin], menu: 'Organisations & Consultants', group: 'Logins' },

  // Consultant Organisation (Agency)
  { label: 'Consultancy Completed', route: '/staff/assessment/completed', roles: [R.Agency], subRoles: ['SiteVerification'], group: 'Consultancy' },
  { label: 'Allot Consultancy', route: '/staff/site-assessment/co-allotment', roles: [R.Agency], subRoles: ['SiteVerification'], group: 'Consultancy' },
  { label: 'Consultancy Monitoring', route: '/staff/monitoring', roles: [R.Agency], subRoles: ['SiteVerification'], group: 'Consultancy' },
  // 2026-12-06 (the product owner, after the Consultant Organisation audit): its handholding milestones against the TAT, as on main.
  { label: 'My cases against TAT', route: '/staff/agency-tat', roles: [R.Agency], subRoles: ['SiteVerification'], group: 'Consultancy' },
  // 2026-12-12 (approved Dashboards panel): the TAT dashboard of its team (or its own cases) and its own payouts, when the Admin ticked the type.
  ...PEOPLE_DASHBOARDS,
  { label: 'Consultants', route: '/staff/users/my-assessors', roles: [R.Agency] },
  { label: 'Old TU Applications', route: '/staff/consultancy/technology', roles: [R.Agency], subRoles: ['FinancialVerification'], whileOldTu: true },

  // Consultant / expert (DesktopAssessor)
  { label: 'Milestone 1', route: '/staff/site-assessment/milestones/1', roles: [R.DesktopAssessor], subRoles: ['SiteVerification'] },
  { label: 'Milestone 2', route: '/staff/site-assessment/milestones/2', roles: [R.DesktopAssessor], subRoles: ['SiteVerification'] },
  { label: 'Milestone 3', route: '/staff/site-assessment/milestones/3', roles: [R.DesktopAssessor], subRoles: ['SiteVerification'] },
  { label: 'Completed', route: '/staff/assessment/completed', roles: [R.DesktopAssessor], subRoles: ['SiteVerification'] },
  { label: 'Old TU Applications', route: '/staff/consultancy/technology', roles: [R.DesktopAssessor], subRoles: ['FinancialVerification'], whileOldTu: true },

  // State coordinator: TU reimbursements
  { label: 'New Transactions', route: '/staff/neft/new', roles: [R.StateCoordinator] },
  { label: 'Approved Transactions', route: '/staff/neft/approved', roles: [R.StateCoordinator] },
  { label: 'Reports', route: '/staff/reports', roles: [R.StateCoordinator] },
  // New in V4: the documents and videos the Admin gave to the account type.
  { label: 'Expenditure', route: '/staff/expenditure', roles: [R.MasterAdmin] },
  { label: 'Expenditure', route: '/staff/expenditure/invoices', roles: [R.Agency] },
  // 2026-11-26 (the user: "put document section", "Observation is missing"): the Incentives Master Admin has both too (Admin
  // gives it its own documents; Quality Observations as it is). It signs in on the main portal only.
  // 2026-11-26 (the user: incentive agency "missing Documents section"): every kind of login, each with its own documents.
  { label: 'Documents', route: '/staff/documents', roles: [R.MasterAdmin, R.Agency, R.DesktopAssessor, R.StateCoordinator, R.Ministry, R.SuperAdmin, R.CitizenFeedback, R.QC], agencyKinds: EVERY_KIND },
  // New in V4: the owners' own logins (sub-users work as their owner on the screens it gives them).
  // 2026-11-16: the ZED team's quality observations, their dashboard and ranking; agencies reply there.
  // 2026-12-03 (approved Ratings module): the login's own monthly rating card, and the supervisor's stars for its team (the API checks
  // again: an agency, not its sub-users, rates its assessors / consultants / verification officers). An agency gets both in a Ratings
  // drop-down; a login with one of them a plain link.
  { label: 'My rating', route: RATINGS_ME_ROUTE, group: 'Ratings', roles: [R.Agency, R.DesktopAssessor] },
  { label: 'Rate my team', route: '/staff/ratings/team', group: 'Ratings', roles: [R.Agency] },
  // 2026-12-11 (approved mock-up): an agency's (itself and its team) and an assessor's (itself) feedback and ratings, when the Admin
  // switched its type on (User Management → Feedback and ratings); the units are not named.
  { label: 'Feedback', route: '/staff/settings/feedback', group: 'Ratings', roles: [R.Agency, R.DesktopAssessor], subRoles: [FEEDBACK_VIEW_SUB_ROLE] },
  { label: 'Ratings', route: '/staff/settings/ratings', group: 'Ratings', roles: [R.Agency, R.DesktopAssessor], subRoles: [RATINGS_VIEW_SUB_ROLE] },
  // 2026-12-14: assessors and consultants see the observations on their own work.
  { label: 'Quality Observations', route: '/staff/quality-observations', roles: [R.Agency, R.DesktopAssessor] },
  { label: 'Sub-Users', route: '/staff/sub-users', roles: [R.Agency] },
  // 2026-12-14 (the user, agency login): Reports last.
  { label: 'Reports', route: '/staff/reports', roles: [R.Agency] },
];

/**
 * Surveillance menu: ZEDCS_SURVEILLANCE Views/Shared/_Layout.cshtml and docs/systems/SURVEILLANCE-ANALYSIS.md 1.1.
 * Not ported: NEFT and Financial Assistance (dead there), the MSME menu, API Incentives (data in main).
 */
export const SURVEILLANCE_MENU: StaffMenuItem[] = [
  // SuperAdmin's (and Ministry's, CitizenFeedback's) as in the live layout; MasterAdmin's link is commented out there.
  { label: 'Failed Transactions', route: '/staff/failed-transactions', roles: [R.SuperAdmin] },
  { label: 'Registered MSME', route: '/staff/registered-msme', roles: [R.SuperAdmin, R.CitizenFeedback, R.Ministry] },
  { label: 'Financial Support', route: '/staff/financial-support', roles: [R.SuperAdmin, R.CitizenFeedback] },
  { label: 'Reports', route: '/staff/reports', roles: [R.SuperAdmin, R.CitizenFeedback, R.Ministry] },
  // Customer History: from Registered MSME for SuperAdmin and Citizen Feedback; QC has no list here, so it keeps the item.
  { label: 'Customer History', route: '/staff/history', roles: [R.QC] },

  // 2026-11-14 (approved frame A): every Admin screen as tiles in groups, with a search (the staff home page).
  { label: 'All settings', route: '/staff/administration', roles: [R.Admin] },
  { label: 'Payments', route: '/staff/fees', roles: [R.Admin], menu: 'Master' },
  { label: 'Sectors', route: '/staff/masters/sectors', roles: [R.Admin], menu: 'Master' },
  { label: '{level}', route: '/staff/masters/parameters/{level}', roles: [R.Admin], menu: 'Questionnaire', perLevel: true },
  // New in V4: the ESG checklist of the surveillance app's assessment (before, a fixed file).
  { label: 'ESG Checklist', route: '/staff/settings/esg-checklist', roles: [R.Admin], menu: 'Questionnaire' },
  // New in V4: the Admin's logins (Master Admin, Ministry, MSME DFO, dashboard), a tab of its own, and the settings.
  { label: 'User Management', route: '/staff/user-management', roles: [R.Admin] },
  { label: 'Captcha Settings', route: '/staff/settings/captcha', roles: [R.Admin], menu: 'Administration' },
  { label: 'Email Settings', route: '/staff/settings/email', roles: [R.Admin], menu: 'Administration' },
  // 2026-11-13: how agencies' certified professionals are verified (per portal).
  { label: 'Professional Verification', route: '/staff/settings/professional-verification', roles: [R.Admin], menu: 'Administration' },
  { label: 'Email Templates', route: '/staff/settings/email-templates', roles: [R.Admin], menu: 'Administration' },
  // 2026-11-21 (the user: "add logger"): the portal's warnings and errors, readable without access to the server.
  { label: 'Server Logs', route: '/staff/settings/server-logs', roles: [R.Admin], menu: 'Administration' },
  { label: 'Texts', route: '/staff/settings/texts', roles: [R.Admin], menu: 'Administration' },
  { label: 'App Forms', route: '/staff/settings/app-forms', roles: [R.Admin], menu: 'Administration' },
  // New in V4: the site tour sections of the site assessor app (main and surveillance only).
  { label: 'Site Tour Sections', route: '/staff/settings/site-tour-sections', roles: [R.Admin], menu: 'Administration' },
  // 2026-11-19 (approved): the reasons an agency picks when it rejects a unit allotted to it.
  { label: 'Rejection Reasons', route: '/staff/settings/rejection-reasons', roles: [R.Admin], menu: 'Administration' },
  { label: 'Certification Levels', route: '/staff/settings/levels', roles: [R.Admin], menu: 'Administration' },

  // 2026-12-08 (the user: "the same regrouping for surveillance master admin too", as the main and Consultancy Master Admins'):
  // three drop-downs (Dashboards, Surveillance, Agencies & Assessors) and the Documents link, nothing under "More". Routes as before.
  // Dashboards: the home, then the TAT and MIS dashboards the Admin gave it (2026-12-06, read only), and an Operation Admin's rating.
  { label: 'Dashboard', route: '/staff/dashboard', roles: [R.MasterAdmin], menu: 'Dashboards', group: 'Dashboards' },
  { label: 'TAT Dashboard', route: '/staff/tat-dashboard', roles: [R.MasterAdmin], subRoles: [TAT_DASHBOARD_SUB_ROLE], menu: 'Dashboards', group: 'Dashboards' },
  { label: 'MIS Dashboard', route: '/staff/mis-dashboard', roles: [R.MasterAdmin], subRoles: [MIS_DASHBOARD_SUB_ROLE], menu: 'Dashboards', group: 'Dashboards' },
  // 2026-12-11 (module tabs): the Financial dashboard's own tab (Handholding / Surveillance), when the Admin gave it.
  { label: 'Financial Dashboard', route: FINANCIAL_DASHBOARD_ROUTE, roles: [R.MasterAdmin], subRoles: [FINANCIAL_DASHBOARD_SUB_ROLE], menu: 'Dashboards', group: 'Dashboards' },
  // 2026-12-11 (approved mock-up): this portal's module's feedback and ratings, view only, when the Admin gave them.
  { label: 'Feedback', route: '/staff/settings/feedback', roles: [R.MasterAdmin], subRoles: [FEEDBACK_VIEW_SUB_ROLE], menu: 'Dashboards', group: 'Feedback and ratings' },
  { label: 'Ratings', route: '/staff/settings/ratings', roles: [R.MasterAdmin], subRoles: [RATINGS_VIEW_SUB_ROLE], menu: 'Dashboards', group: 'Feedback and ratings' },
  // An Operation Admin (a Master Admin's sub-user) is rated; the Master Admin itself is not (no own screens: onlyWithout).
  { label: 'My rating', route: RATINGS_ME_ROUTE, roles: [R.MasterAdmin], onlyWithout: '/staff/sub-users', menu: 'Dashboards', group: 'Dashboards' },
  // Surveillance: the case work in the order a case moves, then the checks.
  { label: 'Surveillance Payment Received', route: '/staff/payments-received', roles: [R.MasterAdmin], menu: 'Surveillance', group: 'Cases' },
  { label: 'Allot Surveillance', route: '/staff/assessment/allot', roles: [R.MasterAdmin], menu: 'Surveillance', group: 'Cases' },
  { label: 'Surveillance Monitoring', route: '/staff/monitoring', roles: [R.MasterAdmin], menu: 'Surveillance', group: 'Cases' },
  { label: 'Surveillance Completed', route: '/staff/assessment/completed', roles: [R.MasterAdmin], menu: 'Surveillance', group: 'Cases' },
  { label: 'Surveillance Rejected', route: '/staff/assessment/rejected', roles: [R.MasterAdmin], menu: 'Surveillance', group: 'Cases' },
  { label: 'Quality Observations', route: '/staff/quality-observations', roles: [R.MasterAdmin], menu: 'Surveillance', group: 'Checks' },
  // 2026-12-06 (Surveillance audit): the page and its API serve the Master Admin here (MayUseFailedTransactions); ZED ID History
  // serves all three portals.
  { label: 'Failed Transactions', route: '/staff/failed-transactions', roles: [R.MasterAdmin], menu: 'Surveillance', group: 'Checks' },
  { label: 'ZED ID History', route: '/staff/history', roles: [R.MasterAdmin], menu: 'Surveillance', group: 'Checks' },
  // Agencies & Assessors: every agency is on this list (block / unblock, Bronze surveillance; 2026-11-19), and the logins.
  { label: 'Assessment Agencies', route: '/staff/users/surveillance-agencies', roles: [R.MasterAdmin], menu: 'Agencies & Assessors', group: 'Agencies' },
  { label: 'Assessors', route: '/staff/users/surveillance-assessors', roles: [R.MasterAdmin], menu: 'Agencies & Assessors', group: 'Agencies' },
  { label: 'Operation Admins', route: '/staff/sub-users', roles: [R.MasterAdmin], menu: 'Agencies & Assessors', group: 'Logins' },
  { label: 'Password Reset Link', route: '/staff/users/password-reset', roles: [R.MasterAdmin], menu: 'Agencies & Assessors', group: 'Logins' },

  // Agency
  // 2026-12-14 (the user, agency login): Allotment next to Dashboard.
  { label: 'Allot Surveillance', route: '/staff/assessment/da-allotment', roles: [R.Agency], subRoles: ['DesktopVerification'], group: 'Allotment' },
  { label: 'Allot Surveillance (Site)', route: '/staff/sa-allotment', roles: [R.Agency], subRoles: ['SiteVerification'], group: 'Allotment' },
  { label: 'Monitoring', route: '/staff/monitoring', roles: [R.Agency], anySubRole: ['SiteVerification', 'DesktopVerification'], group: 'Surveillance' },
  { label: 'Surveillance Completed', route: '/staff/assessment/completed', roles: [R.Agency], anySubRole: ['SiteVerification', 'DesktopVerification'], group: 'Surveillance' },
  // 2026-11-19: every surveillance agency manages (and blocks) its assessors; before, Bronze (desktop) agencies only.
  { label: 'Assessors', route: '/staff/users/surveillance-assessors', roles: [R.Agency], anySubRole: ['SiteVerification', 'DesktopVerification'] },
  { label: 'Surveillance Rejected', route: '/staff/assessment/rejected', roles: [R.Agency], anySubRole: ['SiteVerification', 'DesktopVerification'], group: 'Surveillance' },
  // 2026-12-06 (the product owner, after the Surveillance audit): its surveillance cases against the TAT, as on main and Consultancy.
  { label: 'My cases against TAT', route: '/staff/agency-tat', roles: [R.Agency], anySubRole: ['SiteVerification', 'DesktopVerification'], group: 'Surveillance' },
  // 2026-12-12 (approved Dashboards panel): the TAT dashboard of its team (or its own cases) and its own payouts, when the Admin ticked the type.
  ...PEOPLE_DASHBOARDS,

  // Assessor
  { label: 'Surveillance Assessments', route: '/staff/assessment/da-verification', roles: [R.DesktopAssessor], subRoles: ['DesktopVerification'] },
  // Shown to every assessor, as the live layout does (no sub-role check on these two).
  { label: 'Completed', route: '/staff/assessment/completed', roles: [R.DesktopAssessor] },
  { label: 'Non-Conformances', route: '/staff/assessment/non-conformances', roles: [R.DesktopAssessor] },
  { label: 'Surveillance Assessments (Site)', route: '/staff/remote-assessments', roles: [R.DesktopAssessor], subRoles: ['SiteVerification'] },
  { label: 'Surveillance Rejected', route: '/staff/assessment/rejected', roles: [R.DesktopAssessor] },
  // New in V4: the owners' own logins (sub-users work as their owner on the screens it gives them).
  // 2026-11-16: the ZED team's quality observations, their dashboard and ranking; agencies reply there.
  // 2026-12-03 (approved Ratings module): the login's own monthly rating card, and the supervisor's stars for its team (the API checks
  // again: an agency, not its sub-users, rates its assessors / consultants / verification officers). An agency gets both in a Ratings
  // drop-down; a login with one of them a plain link.
  { label: 'My rating', route: RATINGS_ME_ROUTE, group: 'Ratings', roles: [R.Agency, R.DesktopAssessor] },
  { label: 'Rate my team', route: '/staff/ratings/team', group: 'Ratings', roles: [R.Agency] },
  // 2026-12-11 (approved mock-up): an agency's (itself and its team) and an assessor's (itself) feedback and ratings, when the Admin
  // switched its type on (User Management → Feedback and ratings); the units are not named.
  { label: 'Feedback', route: '/staff/settings/feedback', group: 'Ratings', roles: [R.Agency, R.DesktopAssessor], subRoles: [FEEDBACK_VIEW_SUB_ROLE] },
  { label: 'Ratings', route: '/staff/settings/ratings', group: 'Ratings', roles: [R.Agency, R.DesktopAssessor], subRoles: [RATINGS_VIEW_SUB_ROLE] },
  // 2026-12-14: assessors and consultants see the observations on their own work.
  { label: 'Quality Observations', route: '/staff/quality-observations', roles: [R.Agency, R.DesktopAssessor] },
  { label: 'Sub-Users', route: '/staff/sub-users', roles: [R.Agency] },
  // 2026-11-08: the documents and videos the Admin gives to Surveillance accounts.
  { label: 'Documents', route: '/staff/documents', roles: [R.MasterAdmin, R.Agency, R.DesktopAssessor, R.Ministry, R.SuperAdmin] },
  // 2026-12-14 (the user, agency login): Reports last.
  { label: 'Reports', route: '/staff/reports', roles: [R.Agency] },
];

/**
 * The menu's wording the Admin can change (Administration → Texts → Page wording). The code keeps the English labels
 * (grouping, icons and tracking use them); menuText() / menuGroupText() give the wording shown. A label not listed here
 * (level names) is shown as it is; the incentive groups show groupText(key).label.
 */
const MENU_TEXTS: Readonly<Record<string, () => string>> = {
  'Failed Transactions': () => t('staff.menu.item.failedTransactionsLabel', 'Failed Transactions'),
  'Registered MSMEs': () => t('staff.menu.item.registeredMsmesLabel', 'Registered MSMEs'),
  'Financial Support': () => t('staff.menu.item.financialSupportLabel', 'Financial Support'),
  'Reports': () => t('staff.menu.item.reportsLabel', 'Reports'),
  'Customer History': () => t('staff.menu.item.customerHistoryLabel', 'Customer History'),
  'Assessment Agencies': () => t('staff.menu.item.assessmentAgenciesLabel', 'Assessment Agencies'),
  'Agency Level Allocation': () => t('staff.menu.item.agencyLevelAllocationLabel', 'Agency Level Allocation'),
  'Assessors': () => t('staff.menu.item.assessorsLabel', 'Assessors'),
  'Verification Officers': () => t('staff.menu.item.verificationOfficersLabel', 'Verification Officers'),
  'Payment Received': () => t('staff.menu.item.paymentReceivedLabel', 'Payment Received'),
  'Allot Assessment': () => t('staff.menu.item.allotAssessmentLabel', 'Allot Assessment'),
  'Assessment Monitoring': () => t('staff.menu.item.assessmentMonitoringLabel', 'Assessment Monitoring'),
  'Assessment Completed': () => t('staff.menu.item.assessmentCompletedLabel', 'Assessment Completed'),
  'Rejected Certification': () => t('staff.menu.item.rejectedCertificationLabel', 'Rejected Certification'),
  'Password Reset Link': () => t('staff.menu.item.passwordResetLinkLabel', 'Password Reset Link'),
  'NEFT Admins': () => t('staff.menu.item.neftAdminsLabel', 'NEFT Admins'),
  'ZED ID History': () => t('staff.menu.item.zedIdHistoryLabel', 'ZED ID History'),
  'Monitoring': () => t('staff.menu.item.monitoringLabel', 'Monitoring'),
  'My cases against TAT': () => t('staff.menu.item.myCasesAgainstTatLabel', 'My cases against TAT'),
  'DA Allotment': () => t('staff.menu.item.daAllotmentLabel', 'DA Allotment'),
  'SA Allotment': () => t('staff.menu.item.saAllotmentLabel', 'SA Allotment'),
  'Desktop Verification': () => t('staff.menu.item.desktopVerificationLabel', 'Desktop Verification'),
  'Non-Conformances': () => t('staff.menu.item.nonConformancesLabel', 'Non-Conformances'),
  'Remote & Onsite': () => t('staff.menu.item.remoteAssessmentsLabel', 'Remote & Onsite'),
  'Completed': () => t('staff.menu.item.completedLabel', 'Completed'),
  'Financial Assistance': () => t('staff.menu.item.financialAssistanceLabel', 'Financial Assistance'),
  'Incentive Submissions': () => t('staff.menu.item.incentiveSubmissionsLabel', 'Incentive Submissions'),
  'Upload API Incentives': () => t('staff.menu.item.uploadApiIncentivesLabel', 'Upload API Incentives'),
  'Incentives Dashboard': () => t('staff.menu.item.incentivesDashboardLabel', 'Dashboard'),
  // 2026-12-09: the Dashboard Admin's entry (its own Dashboard is the certification one).
  'Incentives dashboard': () => t('staff.menu.item.incentivesDashboardAdminLabel', 'Incentives Dashboard'),
  'NEFT: New Transactions': () => t('staff.menu.item.neftNewTransactionsLabel', 'NEFT: New Transactions'),
  'NEFT: Approved Transactions': () => t('staff.menu.item.neftApprovedTransactionsLabel', 'NEFT: Approved Transactions'),
  'NEFT: Rejected Transactions': () => t('staff.menu.item.neftRejectedTransactionsLabel', 'NEFT: Rejected Transactions'),
  'All settings': () => t('staff.menu.item.allSettingsLabel', 'All settings'),
  'Documents/Videos': () => t('staff.menu.item.documentsVideosLabel', 'Documents/Videos'),
  'Sectors': () => t('staff.menu.item.sectorsLabel', 'Sectors'),
  'Payments': () => t('staff.menu.item.paymentsLabel', 'Payments'),
  'State Subsidies': () => t('staff.menu.item.stateSubsidiesLabel', 'State Subsidies'),
  'Expenditure Rates': () => t('staff.menu.item.expenditureRatesLabel', 'Expenditure Rates'),
  'Subsidy Regions': () => t('staff.menu.item.subsidyRegionsLabel', 'Subsidy Regions'),
  'LG Directory': () => t('staff.menu.item.lgDirectoryLabel', 'LG Directory'),
  'ESG Checklist': () => t('staff.menu.item.esgChecklistLabel', 'ESG Checklist'),
  'Categories': () => t('staff.menu.item.categoriesLabel', 'Categories'),
  'Technologies': () => t('staff.menu.item.technologiesLabel', 'Technologies'),
  'Main Dashboard Cards': () => t('staff.menu.item.mainDashboardCardsLabel', 'Main Dashboard Cards'),
  'Incentive Schemes': () => t('staff.menu.item.incentiveSchemesLabel', 'Incentive Schemes'),
  'Scheme Applications': () => t('staff.menu.item.schemeApplicationsLabel', 'Scheme Applications'),
  'Scheme Allotment': () => t('staff.menu.item.schemeAllotmentLabel', 'Scheme Allotment'),
  'Scheme QC': () => t('staff.menu.item.schemeQcLabel', 'Scheme QC'),
  'Scheme Verification': () => t('staff.menu.item.schemeVerificationLabel', 'Scheme Verification'),
  'Incentive Verification Agencies': () => t('staff.menu.item.incentiveVerificationAgenciesLabel', 'Incentive Verification Agencies'),
  'Scheme Onsite Allotment': () => t('staff.menu.item.schemeOnsiteAllotmentLabel', 'Scheme Onsite Allotment'),
  'Scheme Onsite QC': () => t('staff.menu.item.schemeOnsiteQcLabel', 'Scheme Onsite QC'),
  'User Management': () => t('staff.menu.item.userManagementLabel', 'User Management'),
  'Captcha Settings': () => t('staff.menu.item.captchaSettingsLabel', 'Captcha Settings'),
  'Email Settings': () => t('staff.menu.item.emailSettingsLabel', 'Email Settings'),
  'Professional Verification': () => t('staff.menu.item.professionalVerificationLabel', 'Professional Verification'),
  'Payment Gateway and Invoices': () => t('staff.menu.item.paymentGatewayAndInvoicesLabel', 'Payment Gateway and Invoices'),
  'Email Templates': () => t('staff.menu.item.emailTemplatesLabel', 'Email Templates'),
  'Server Logs': () => t('staff.menu.item.serverLogsLabel', 'Server Logs'),
  'Data health': () => t('staff.menu.item.dataHealthLabel', 'Data health'),
  'Maintenance mode': () => t('staff.menu.item.maintenanceModeLabel', 'Maintenance mode'),
  'Face Check': () => t('staff.menu.item.faceCheckLabel', 'Face Check'),
  'Branding': () => t('staff.menu.item.brandingLabel', 'Branding'),
  'Texts': () => t('staff.menu.item.textsLabel', 'Texts'),
  'Feedback': () => t('staff.menu.item.feedbackLabel', 'Feedback'),
  'App Forms': () => t('staff.menu.item.appFormsLabel', 'App Forms'),
  'Site Tour Sections': () => t('staff.menu.item.siteTourSectionsLabel', 'Site Tour Sections'),
  'Submission Checklists': () => t('staff.menu.item.submissionChecklistsLabel', 'Submission Checklists'),
  'Observation Reasons': () => t('staff.menu.item.observationReasonsLabel', 'Observation Reasons'),
  'Rejection Reasons': () => t('staff.menu.item.rejectionReasonsLabel', 'Rejection Reasons'),
  'TAT (Turnaround Time)': () => t('staff.menu.item.tatTurnaroundTimeLabel', 'TAT (Turnaround Time)'),
  // 2026-12-08: the Admin's dashboard entry, worded as the home link before it.
  'Dashboard': () => t('staff.layout.menu.dashboardLink', 'Dashboard'),
  'TAT Dashboard': () => t('staff.menu.item.tatDashboardLabel', 'TAT Dashboard'),
  'MIS Dashboard': () => t('staff.menu.item.misDashboardLabel', 'MIS Dashboard'),
  'MIS Targets': () => t('staff.menu.item.misTargetsLabel', 'MIS Targets'),
  'My Targets': () => t('staff.menu.item.myTargetsLabel', 'My Targets'),
  'Incentive TAT': () => t('staff.menu.item.incentiveTatLabel', 'Incentive TAT'),
  'API Integrations': () => t('staff.menu.item.apiIntegrationsLabel', 'API Integrations'),
  'Links': () => t('staff.menu.item.linksLabel', 'Links'),
  'Public website': () => t('staff.menu.item.publicWebsiteLabel', 'Public website'),
  'Certification Levels': () => t('staff.menu.item.certificationLevelsLabel', 'Certification Levels'),
  'Expenditure': () => t('staff.menu.item.expenditureLabel', 'Expenditure'),
  'Documents': () => t('staff.menu.item.documentsLabel', 'Documents'),
  'Quality Observations': () => t('staff.menu.item.qualityObservationsLabel', 'Quality Observations'),
  'Operation Admins': () => t('staff.menu.item.operationAdminsLabel', 'Operation Admins'),
  'Sub-Users': () => t('staff.menu.item.subUsersLabel', 'Sub-Users'),
  'Registered MSME': () => t('staff.menu.item.registeredMsmeLabel', 'Registered MSME'),
  'Allot Consultancy': () => t('staff.menu.item.allotConsultancyLabel', 'Allot Consultancy'),
  'Consultant Organisations': () => t('staff.menu.item.consultantOrganisationsLabel', 'Consultant Organisations'),
  'Consultants': () => t('staff.menu.item.consultantsLabel', 'Consultants'),
  'Consultancy Completed': () => t('staff.menu.item.consultancyCompletedLabel', 'Consultancy Completed'),
  'Technology Upgradation': () => t('staff.menu.item.technologyUpgradationLabel', 'Technology Upgradation'),
  'Old TU Applications': () => t('staff.menu.item.oldTuApplicationsLabel', 'Old TU Applications'),
  'Consultancy Monitoring': () => t('staff.menu.item.consultancyMonitoringLabel', 'Consultancy Monitoring'),
  'Milestone 1': () => t('staff.menu.item.milestone1Label', 'Milestone 1'),
  'Milestone 2': () => t('staff.menu.item.milestone2Label', 'Milestone 2'),
  'Milestone 3': () => t('staff.menu.item.milestone3Label', 'Milestone 3'),
  'New Transactions': () => t('staff.menu.item.newTransactionsLabel', 'New Transactions'),
  'Approved Transactions': () => t('staff.menu.item.approvedTransactionsLabel', 'Approved Transactions'),
  'Allot Surveillance': () => t('staff.menu.item.allotSurveillanceLabel', 'Allot Surveillance'),
  'Surveillance Payment Received': () => t('staff.menu.item.surveillancePaymentReceivedLabel', 'Surveillance Payment Received'),
  'Surveillance Monitoring': () => t('staff.menu.item.surveillanceMonitoringLabel', 'Surveillance Monitoring'),
  'Surveillance Completed': () => t('staff.menu.item.surveillanceCompletedLabel', 'Surveillance Completed'),
  'Surveillance Rejected': () => t('staff.menu.item.surveillanceRejectedLabel', 'Surveillance Rejected'),
  'Allot Surveillance (Site)': () => t('staff.menu.item.allotSurveillanceSiteLabel', 'Allot Surveillance (Site)'),
  'Surveillance Assessments': () => t('staff.menu.item.surveillanceAssessmentsLabel', 'Surveillance Assessments'),
  'Surveillance Assessments (Site)': () => t('staff.menu.item.surveillanceAssessmentsSiteLabel', 'Surveillance Assessments (Site)'),
  'Ratings': () => t('staff.menu.item.ratingsLabel', 'Ratings'),
  'My rating': () => t('staff.menu.item.myRatingLabel', 'My rating'),
  'Rate my team': () => t('staff.menu.item.rateMyTeamLabel', 'Rate my team'),
  // The four incentive groups: the wording of the incentive pages (staff.incentives.group.*.label).
  ...Object.fromEntries(INCENTIVE_GROUPS.map((g) => [g.label, () => groupText(g.key).label])),
};

const MENU_GROUP_TEXTS: Readonly<Record<string, () => string>> = {
  'Agencies': () => t('staff.menu.group.agenciesLabel', 'Agencies'),
  'Assessment': () => t('staff.menu.group.assessmentLabel', 'Assessment'),
  'Allotment': () => t('staff.menu.group.allotmentLabel', 'Allotment'),
  'Schemes': () => t('staff.menu.group.schemesLabel', 'Schemes'),
  'Master': () => t('staff.menu.group.masterLabel', 'Master'),
  'Questionnaire': () => t('staff.menu.group.questionnaireLabel', 'Questionnaire'),
  'Technology Upgradation': () => t('staff.menu.group.technologyUpgradationLabel', 'Technology Upgradation'),
  'Incentives': () => t('staff.menu.group.incentivesLabel', 'Incentives'),
  'Administration': () => t('staff.menu.group.administrationLabel', 'Administration'),
  // 2026-12-08 (approved Admin menu regroup): the Admin's drop-downs and their headings.
  'Dashboards': () => t('staff.menu.group.dashboardsLabel', 'Dashboards'),
  'Admin Assessment': () => t('staff.menu.group.adminAssessmentLabel', 'Assessment'),
  'Fees & Finance': () => t('staff.menu.group.feesFinanceLabel', 'Fees & Finance'),
  'Incentives & TU': () => t('staff.menu.group.incentivesTuLabel', 'Incentives & TU'),
  'Content & Messages': () => t('staff.menu.group.contentMessagesLabel', 'Content & Messages'),
  'Users & System': () => t('staff.menu.group.usersSystemLabel', 'Users & System'),
  'TAT': () => t('staff.menu.group.tatLabel', 'TAT (turnaround time)'),
  'Feedback and ratings': () => t('staff.menu.group.feedbackRatingsLabel', 'Feedback and ratings'),
  'Levels and questions': () => t('staff.menu.group.levelsQuestionsLabel', 'Levels and questions'),
  'Workflow rules': () => t('staff.menu.group.workflowRulesLabel', 'Workflow rules'),
  'Users': () => t('staff.menu.group.usersLabel', 'Users'),
  // 2026-12-09 (Dashboard Admin menu regroup).
  'Finance': () => t('staff.menu.group.financeLabel', 'Finance'),
  'Reports & Documents': () => t('staff.menu.group.reportsDocumentsLabel', 'Reports & Documents'),
  // 2026-12-08 (approved Master Admin menu regroup).
  'Certification': () => t('staff.menu.group.certificationLabel', 'Certification'),
  'Cases': () => t('staff.menu.group.casesLabel', 'Cases'),
  'Checks': () => t('staff.menu.group.checksLabel', 'Checks'),
  'Agencies & Assessors': () => t('staff.menu.group.agenciesAssessorsLabel', 'Agencies & Assessors'),
  'Logins': () => t('staff.menu.group.loginsLabel', 'Logins'),
  // 2026-12-08 (Consultancy Master Admin menu regroup).
  'Organisations & Consultants': () => t('staff.menu.group.organisationsConsultantsLabel', 'Organisations & Consultants'),
  'Organisations': () => t('staff.menu.group.organisationsLabel', 'Organisations'),
  'System': () => t('staff.menu.group.systemLabel', 'System'),
  'Ratings': () => t('staff.menu.group.ratingsLabel', 'Ratings'),
  'Consultancy Monitoring': () => t('staff.menu.group.consultancyMonitoringLabel', 'Consultancy Monitoring'),
  'Consultancy': () => t('staff.menu.group.consultancyLabel', 'Consultancy'),
  'Surveillance Monitoring': () => t('staff.menu.group.surveillanceMonitoringLabel', 'Surveillance Monitoring'),
  'Surveillance': () => t('staff.menu.group.surveillanceLabel', 'Surveillance'),
};

/** The wording shown for a menu entry's label (the Admin's, or the label itself). */
export function menuText(label: string): string {
  return MENU_TEXTS[label]?.() ?? label;
}

/** The wording shown for a drop-down's name or a heading inside one. */
export function menuGroupText(name: string | null | undefined): string {
  return name ? (MENU_GROUP_TEXTS[name]?.() ?? name) : '';
}

export const MENUS: Record<PortalSystem, StaffMenuItem[]> = { main: MAIN_MENU, consultancy: CONSULTANCY_MENU, surveillance: SURVEILLANCE_MENU };

/** The system of this build for the staff pages that differ per portal (a token, so specs can render each variant). */
/**
 * The role as people say it (2026-11-08): Dashboard Admin (RoleId 10), NEFT Admin or MSME DFO (RoleId 6), on Consultancy the
 * Consultant Organisation (2) and Consultant (3), otherwise the role name with spaces ("MasterAdmin" -> "Master Admin").
 */
export function staffRoleName(
  user: { roleId: number; role?: string | null; isNeftAdmin?: boolean; actingUserId?: string | null; subRoles?: readonly string[] | null } | null | undefined,
  system: PortalSystem = PORTAL_SYSTEM,
): string {
  if (!user) return '';
  // 2026-11-16: a sub-user (it signs in as its owner) is named for itself: a Master Admin's are its Operation Admins.
  if (user.actingUserId) {
    if (user.roleId === R.MasterAdmin) return t('staff.menu.role.operationAdminLabel', 'Operation Admin');
    return t('staff.menu.role.subUserLabel', '{role} Sub-User', { role: staffRoleName({ ...user, actingUserId: null }, system) });
  }
  if (user.roleId === 10) return t('staff.menu.role.dashboardAdminLabel', 'Dashboard Admin');
  // 2026-11-24: a Master Admin of the incentive screens only.
  if (isIncentivesAdmin(user)) return t('staff.menu.role.incentivesMasterAdminLabel', 'Incentives Master Admin');
  // 2026-11-26: an incentive verification agency's assessor is its Verification Officer.
  if (user.roleId === R.DesktopAssessor && ['desktop', 'onsite'].includes(agencyKindOf(user.subRoles ?? []))) return INCENTIVE_OFFICER.assessor;
  if (user.roleId === 6) return user.isNeftAdmin ? t('staff.menu.role.neftAdminLabel', 'NEFT Admin') : t('staff.menu.role.msmeDfoLabel', 'MSME DFO');
  // 2026-11-15: Consultancy's agencies and assessors are its Consultant Organisations and Consultants ("Desktop Assessor, ZED Handholding").
  // 2026-12-06 (Consultant audit): the signed-in consultant is a "Consultant" ; no technical experts since 2026-12-24.
  if (system === 'consultancy' && (user.roleId === R.Agency || user.roleId === R.DesktopAssessor))
    return user.roleId === R.Agency ? LABELS.consultancy.agency : t('staff.menu.role.consultantLabel', 'Consultant');
  // 2026-12-17 (certification e2e: SAX1 read "Desktop Assessor"): an assessor (RoleId 3) is named by its verification types: desktop
  // only = Desktop Assessor, site only = Site Assessor, both (or none given) = Assessor.
  if (user.roleId === R.DesktopAssessor) {
    const subs = user.subRoles ?? [];
    const desk = subs.includes('DesktopVerification');
    const site = subs.includes('SiteVerification');
    if (desk && !site) return t('staff.menu.role.desktopAssessorLabel', 'Desktop Assessor');
    if (site && !desk) return t('staff.menu.role.siteAssessorLabel', 'Site Assessor');
    return t('staff.menu.role.assessorLabel', 'Assessor');
  }
  return (user.role ?? '').replace(/([a-z])([A-Z])/g, '$1 $2');
}

export const STAFF_SYSTEM = new InjectionToken<PortalSystem>('STAFF_SYSTEM', { providedIn: 'root', factory: () => PORTAL_SYSTEM });

/** The menu of this build. */
export const STAFF_MENU: StaffMenuItem[] = MENUS[PORTAL_SYSTEM];

/**
 * Roles whose legacy home page was Dashboard/Index, and (new in V4) the Admin, who gets MasterAdmin's dashboard on
 * every system; the others keep the card home.
 */
export const DASHBOARD_ROLE_IDS: number[] = [R.SuperAdmin, R.MasterAdmin, R.Admin, R.Ministry, R.Agency, R.DesktopAssessor, R.CitizenFeedback, R.QC];

/**
 * Where the old login sent a role on each system (UserController.Login), when not to the dashboard. The Admin's old
 * landing pages (Consultancy's Bronze questionnaire, Surveillance's fee master) give way to the dashboard.
 */
export const HOME_ROUTES: Record<PortalSystem, Partial<Record<number, string>>> = {
  main: {},
  consultancy: { [R.StateCoordinator]: '/staff/neft/new' },
  surveillance: {},
};

/** The landing page of a role after sign-in, or null for the card home (2026-11-24: the Incentives Master Admin's dashboard). */
export function homeFor(roleId: number, system: PortalSystem = PORTAL_SYSTEM, subRoles: readonly string[] = []): string | null {
  // 2026-11-26: an incentive verification agency (desktop / onsite) too: its applications on the incentives dashboard.
  if (isIncentivesAdmin({ roleId, subRoles }) || (roleId === StaffRole.Agency && ['desktop', 'onsite'].includes(agencyKindOf(subRoles)))) return INCENTIVES_DASHBOARD_ROUTE;
  return HOME_ROUTES[system][roleId] ?? (DASHBOARD_ROLE_IDS.includes(roleId) ? '/staff/dashboard' : null);
}

/**
 * The menu with its per-level placeholders expanded: one entry per level, in the Admin's order (the old portal's
 * questionnaire address for Bronze, Silver and Gold). Reads the levels' signal, so a computed menu follows them.
 */
export function expandLevels(items: readonly StaffMenuItem[]): StaffMenuItem[] {
  return items.flatMap((i) =>
    !i.perLevel
      ? [i]
      : allLevels().map((l) => {
          const { perLevel: _, legacyPath, ...item } = i;
          return {
            ...item,
            label: i.label.replace('{level}', levelName(l.code) || l.name),
            route: i.route?.replace('{level}', l.code),
            // The old portal had the pages of Bronze, Silver and Gold only.
            ...(legacyPath && isLegacyLevel(l.code) ? { legacyPath: legacyPath.replace('{level}', l.code) } : {}),
          };
        }),
  );
}

/**
 * The entry is for this login: its roles, its sub-roles (all of `subRoles`, one of `anySubRole`) and its kinds of agency.
 * 2026-11-21 (Assessor UI audit): also what the screens' route guards check ({@link menuScreenAllows}).
 */
export function menuItemAllows(
  item: Pick<StaffMenuItem, 'roles' | 'subRoles' | 'anySubRole' | 'agencyKinds'>,
  roleId: number,
  subRoles: readonly string[],
): boolean {
  return (
    item.roles.includes(roleId) &&
    (item.agencyKinds ?? ASSESSMENT_ONLY).includes(agencyKindOf(subRoles)) &&
    (item.subRoles ?? []).every((s) => subRoles.includes(s)) &&
    (!item.anySubRole || item.anySubRole.some((s) => subRoles.includes(s)))
  );
}

/**
 * 2026-11-21 (Assessor UI audit: an assessor without the sub-role opened Financial Assistance by its address): whether a menu
 * entry of this portal for the screen's route is for this login (the same check as the menu); null when this portal's menu has
 * no entry for it (the screen is opened from links only, and its route keeps its own role check).
 */
export function menuScreenAllows(route: string, roleId: number, subRoles: readonly string[], system: PortalSystem = PORTAL_SYSTEM): boolean | null {
  const entries = expandLevels(MENUS[system]).filter((i) => i.route === route);
  return entries.length ? entries.some((i) => menuItemAllows(i, roleId, subRoles)) : null;
}

/**
 * 2026-11-22 (Consultant Organisation audit: a sub-user could not open the ZED team's documents at all): screens of the owner's
 * menu every sub-user has, whatever it was given (the API's SubUserPermissions.AlwaysReadable). Not a limited Dashboard Admin
 * (role 10), whose screens (Documents among them) are the Admin's ticks.
 */
// 2026-11-26: and the incentives dashboard, an incentive verification agency's home (its sub-users' too).
// 2026-12-03: and My rating (an Operation Admin's own card; an agency sub-user sees its agency's).
const SUB_USER_ALWAYS_OPEN = ['/staff/documents', INCENTIVES_DASHBOARD_ROUTE, RATINGS_ME_ROUTE];

export function subUserAlwaysOpen(route: string | undefined, roleId: number, subRoles: readonly string[] = []): boolean {
  // 2026-12-03 (approved MIS module): an owner's "My Targets" whatever screens the login was given (a Dashboard Admin's ticks, an
  // Incentives Master Admin's pages); the sub-role is never given to an Operation Admin.
  if (route === MIS_MY_TARGETS_ROUTE && subRoles.includes(MIS_OWNER_SUB_ROLE)) return true;
  // (2026-11-26: an Incentives Master Admin's Operation Admin too: its owner has a Documents page now.)
  return !!route && roleId !== StaffRole.SuperAdmin && SUB_USER_ALWAYS_OPEN.includes(route);
}

/**
 * The menu of a role. A sub-user (operation admin, agency sub-user) gets its owner's menu limited to the screens its owner
 * gave it (`permissionRoutes`, from the sign-in); the API checks them again.
 */
export function menuFor(
  roleId: number,
  subRoles: readonly string[],
  system: PortalSystem = PORTAL_SYSTEM,
  permissionRoutes?: readonly string[] | null,
): StaffMenuItem[] {
  return expandLevels(MENUS[system]).filter(
    (i) =>
      menuItemAllows(i, roleId, subRoles) &&
      (!permissionRoutes || subUserAlwaysOpen(i.route, roleId, subRoles) || (!!i.route && permissionRoutes.some((r) => i.route === r || i.route!.startsWith(r + '/')))) &&
      (!i.onlyWithout || (!!permissionRoutes && !permissionRoutes.includes(i.onlyWithout))),
  );
}
