import { inject } from '@angular/core';
import { ActivatedRouteSnapshot, CanActivateFn, Router, RouterStateSnapshot, Routes } from '@angular/router';
import { AuthService, authGuard } from '@zed/shared';
import { blockedScreen } from '../sub-user-screens';
import { CONSULTANCY_PATHS, consultancyScreen } from './consultancy-paths';
import { StaffRole } from '../staff-menu';
import { PORTAL_SYSTEM } from '../../portal-system';
import { unsavedChangesGuard } from '../unsaved-changes.guard';

const masterAdmin = authGuard('/staff', [StaffRole.MasterAdmin]);
const agency = authGuard('/staff', [StaffRole.Agency]);
const agencyOrMaster = authGuard('/staff', [StaffRole.Agency, StaffRole.MasterAdmin]);

/** 2026-11-21 (UI audit): the Consultancy build names the agencies Consultant Organisations and the assessors Consultants. */
const CONSULTANCY = PORTAL_SYSTEM === 'consultancy';

/**
 * User management screens (children of `staff`, mounted at `staff/users`). The API checks the roles
 * again; the guards only keep other roles off pages they cannot use.
 */
const MAIN_USERS_ROUTES: Routes = [
  {
    path: 'agencies',
    title: CONSULTANCY ? 'ZED | Consultant Organisations' : 'ZED | Assessment Agencies',
    canActivate: [masterAdmin],
    data: { mode: 'all' },
    loadComponent: () => import('./agencies').then((m) => m.AgenciesPage),
  },
  {
    path: 'bronze-agencies',
    title: 'ZED | Agency Level Allocation',
    canActivate: [masterAdmin],
    data: { mode: 'levels' },
    loadComponent: () => import('./agencies').then((m) => m.AgenciesPage),
  },
  {
    path: 'agencies/new',
    title: CONSULTANCY ? 'ZED | Add Consultant Organisation' : 'ZED | Add Assessment Agency',
    canActivate: [masterAdmin],
    loadComponent: () => import('./agency-form').then((m) => m.AgencyFormPage),
  },
  {
    path: 'agencies/:userId',
    title: CONSULTANCY ? 'ZED | Consultant Organisation' : 'ZED | Assessment Agency',
    canActivate: [masterAdmin],
    loadComponent: () => import('./agency-form').then((m) => m.AgencyFormPage),
  },
  {
    path: 'assessors',
    title: CONSULTANCY ? 'ZED | Consultants' : 'ZED | Assessors',
    canActivate: [masterAdmin],
    loadComponent: () => import('./assessor-list').then((m) => m.AssessorListPage),
  },
  {
    path: 'my-assessors',
    title: CONSULTANCY ? 'ZED | Consultants' : 'ZED | Assessors',
    canActivate: [agency],
    loadComponent: () => import('./my-assessors').then((m) => m.MyAssessorsPage),
  },
  {
    path: 'assessors/new',
    title: CONSULTANCY ? 'ZED | Add Consultant' : 'ZED | Add Assessor',
    canActivate: [agency],
    canDeactivate: [unsavedChangesGuard],
    loadComponent: () => import('./assessor-form').then((m) => m.AssessorFormPage),
  },
  {
    path: 'assessors/:userId',
    title: CONSULTANCY ? 'ZED | Consultant' : 'ZED | Assessor',
    canActivate: [agencyOrMaster],
    canDeactivate: [unsavedChangesGuard],
    loadComponent: () => import('./assessor-form').then((m) => m.AssessorFormPage),
  },
  {
    path: 'organisation-tree',
    title: 'ZED | Organisation Tree',
    canActivate: [masterAdmin],
    loadComponent: () => import('./organisation-tree').then((m) => m.OrganisationTreePage),
  },
  {
    path: 'password-reset',
    title: 'ZED | Password Reset Link',
    canActivate: [masterAdmin],
    loadComponent: () => import('./password-reset-link').then((m) => m.PasswordResetLinkPage),
  },
  // The Master Admin's NEFT Admins (2026-11-07; main portal: the API answers only there).
  {
    path: 'neft-admins',
    title: 'ZED | NEFT Admins',
    canActivate: [masterAdmin],
    data: { mode: 'neft' },
    loadComponent: () => import('../user-management/accounts').then((m) => m.AccountsPage),
  },
];

/** Surveillance: agencies and assessors are mastered in main; this portal only views and blocks them. */
const SURVEILLANCE_USERS_ROUTES: Routes = [
  {
    path: 'surveillance-agencies',
    title: 'ZED | Assessment Agencies',
    canActivate: [masterAdmin],
    data: { kind: 'agencies' },
    loadComponent: () => import('./surveillance-users').then((m) => m.SurveillanceUsersPage),
  },
  {
    path: 'surveillance-assessors',
    title: 'ZED | Assessors',
    canActivate: [agencyOrMaster],
    data: { kind: 'assessors' },
    loadComponent: () => import('./surveillance-users').then((m) => m.SurveillanceUsersPage),
  },
  {
    path: 'organisation-tree',
    title: 'ZED | Organisation Tree',
    canActivate: [masterAdmin],
    loadComponent: () => import('./organisation-tree').then((m) => m.OrganisationTreePage),
  },
  {
    path: 'password-reset',
    title: 'ZED | Password Reset Link',
    canActivate: [masterAdmin],
    loadComponent: () => import('./password-reset-link').then((m) => m.PasswordResetLinkPage),
  },
];

/** A sub-user's screen check under the new address (subUserScreenGuard knows the screens by their shared paths). */
// 2026-12-15 (the user: Consultant Organisations / Consultants menu "not working"): a function declaration, defined before the
// routes below are built; as a const declared after USERS_ROUTES the production build put undefined among the guards and every
// visit to these screens failed ("Cannot convert undefined or null to object").
export function consultancyScreenGuard(_route: ActivatedRouteSnapshot, state: RouterStateSnapshot): ReturnType<CanActivateFn> {
  const user = inject(AuthService).currentUser();
  if (!user?.permissionRoutes) return true;
  const blocked = blockedScreen(consultancyScreen(state.url), user.roleId, user.subRoles ?? [], user.permissionRoutes);
  return blocked ? inject(Router).createUrlTree(['/staff/no-access'], { queryParams: { screen: blocked } }) : true;
}

/** Each agencies / assessors / my-assessors route under its consultancy name, and the old path forwarding to it. */
export function consultancyPaths(routes: Routes): Routes {
  return routes.flatMap((r) => {
    const [head, ...rest] = (r.path ?? '').split('/');
    const to = CONSULTANCY_PATHS[head];
    if (!to) return [r];
    const path = [to, ...rest].join('/');
    return [{ ...r, path, canActivate: [...(r.canActivate ?? []), consultancyScreenGuard] }, { path: r.path, redirectTo: path, pathMatch: 'full' as const }];
  });
}

/**
 * The user screens of this build. Consultancy: the same pages for Consultant Organisations and Consultants/Experts,
 * without Bronze assessment agencies.
 */
export const USERS_ROUTES: Routes =
  PORTAL_SYSTEM === 'surveillance'
    ? SURVEILLANCE_USERS_ROUTES
    : PORTAL_SYSTEM === 'consultancy'
      ? consultancyPaths(MAIN_USERS_ROUTES.filter((r) => r.path !== 'bronze-agencies'))
      : MAIN_USERS_ROUTES;
