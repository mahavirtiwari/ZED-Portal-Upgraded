import { inject } from '@angular/core';
import { Routes } from '@angular/router';
import { STAFF_SYSTEM, StaffRole } from '../staff-menu';
import { staffScreenGuard } from '../assessment/assessment-shared';

/**
 * Remote (video) assessment screen (children of `staff`, mounted at `staff/remote`), opened from the
 * ASSESS link of the Remote/Onsite Assessment list. Desktop assessors with the site verification
 * sub-role, as the list; the API checks the allotment again.
 */
export const REMOTE_ROUTES: Routes = [
  {
    path: ':zedId/:certification',
    // 2026-12-06 (Surveillance audit): on that portal the screen serves every surveillance assessment, onsite visits included.
    title: () => (inject(STAFF_SYSTEM) === 'surveillance' ? 'ZED | Surveillance Assessment' : 'ZED | Remote Assessment'),
    canActivate: [staffScreenGuard([StaffRole.DesktopAssessor], ['SiteVerification'])],
    loadComponent: () => import('./remote-assessment').then((m) => m.RemoteAssessmentPage),
  },
];
