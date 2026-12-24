import { Routes } from '@angular/router';
import { authGuard } from '@zed/shared';
import { PORTAL_SYSTEM } from '../../portal-system';
import { StaffRole } from '../staff-menu';

const admin = authGuard('/staff', [StaffRole.Admin]);

/**
 * Assessment fee master (children of `staff`, mounted at `staff/fees`): the Fee Structure on Main and Surveillance,
 * Consultancy's handholding fee per milestone (on main, the Admin's portal switch picks which). The API checks the role again.
 */
export const FEES_ROUTES: Routes = [
  {
    path: '', title: PORTAL_SYSTEM === 'consultancy' ? 'ZED | Handholding Payments' : PORTAL_SYSTEM === 'main' ? 'ZED | Payments' : 'ZED | Fee Structure',
    canActivate: [admin], loadComponent: () => import('./fees-host').then((m) => m.FeesHostPage),
  },
  // 2026-11-18 (approved design "Expenditure monitoring"): what the agencies and consultant organisations are paid per case.
  {
    path: 'expenditure-rates', title: 'ZED | Expenditure Rates',
    canActivate: [admin], loadComponent: () => import('./expenditure-rates').then((m) => m.ExpenditureRatesPage),
  },
  // 2026-12-24 (the user): a state's subsidy on or off per state and level, for certification and handholding.
  {
    path: 'state-subsidies', title: 'ZED | State Subsidies',
    canActivate: [admin], loadComponent: () => import('./state-subsidies').then((m) => m.StateSubsidiesPage),
  },
];
