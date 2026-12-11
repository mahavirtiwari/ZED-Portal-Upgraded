import { HttpClient } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { PortalSwitchComponent } from '../admin-portal';
import { FeedbackAccessPanel } from './feedback-access';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute } from '@angular/router';
import { MessageResponse, apiErrorMessage } from '@zed/shared';
import { Observable, firstValueFrom } from 'rxjs';
import { PagedView, PagerComponent } from '../pager';
import { MultiSelect } from '../users/multi-select';
import { ReasonAsk, ReasonDialog } from '../users/reason-dialog';
import { TextPipe, t } from '../../content/page-text';
import { PageHead } from '../../msme/shared/page-head';
import { ListCount, ListCounts } from '../list-counts';
import { RowMenu, RowMenuItem } from '../row-menu';
import { ConfirmAsk, ConfirmDialog } from '../confirm-dialog';
import { ToastService } from '../toast';
import { staffCrumbs } from '../staff-crumbs';
import { plain } from '../users/user-display';
import { BlockPeriodRequest, blockedLabel } from '../users/block-duration';
import { revealError } from '../reveal-error';
import { TestRecordTick } from '../settings/test-record-tick';

interface AccountType {
  /**
   * The login type's id on this page: the role (Users.RoleId), but 107 for the Incentives Master Admin (2026-11-24: a Master
   * Admin, role 7, with only the incentive screens). The API sends it as `typeId`; `role` is then the role.
   */
  roleId: number;
  typeId?: number;
  role?: number;
  label: string;
  needsState: boolean;
  /** Master Admin and Ministry (2026-11-07): MSME category and certification levels. */
  hasScope?: boolean;
  /** Master Admin: also the applicable states. */
  hasStateScope?: boolean;
  /** Dashboard Admin (2026-11-07): the screens the Admin ticks per portal. */
  hasScreens?: boolean;
  /** False where existing logins are only listed (a Dashboard Admin is added on the main portal). */
  canAdd?: boolean;
  /** False for the MSME DFO (category, states and districts; no levels). */
  hasLevels?: boolean;
  /** MSME DFO (2026-11-07): the districts among its states, and its NEFT lists. */
  hasDistricts?: boolean;
  hasNeftLists?: boolean;
  /** 2026-12-03 (approved TAT dashboard): the Master Admin types on main: the "TAT dashboard" tick (Users.DashboardAccess). */
  hasTatDashboard?: boolean;
  /** 2026-12-03: the dashboards' states (Users.DashboardStates; none = all India), on main. */
  hasDashboardStates?: boolean;
  /** 2026-12-06: the Consultancy Master Admin: the TAT and MIS dashboards, but not the editing of the MIS targets (main's). */
  noMisEdit?: boolean;
  /** 2026-12-09: the Consultancy / Surveillance Master Admin: no "Feedback" / "Ratings" ticks (main's units). */
  noFeedbackViews?: boolean;
  /** 2026-12-11: the Ministry and the MSME DFO (main): the Financial dashboard's tabs, ticked as a Dashboard Admin's. */
  hasFinancialTabs?: boolean;
}

/** 2026-12-11 (approved design): the Financial dashboard's module tabs (FinancialDashboardTabs), in order. */
const FINANCIAL_TABS = ['certification', 'handholding', 'surveillance', 'incentives'];

interface StateDistricts {
  stateCode: string;
  stateName: string;
  districts: { code: string; name: string }[];
}

/** A screen a Dashboard Admin can be given on a portal (Zed.Core DashboardScreens). */
interface ScreenOption {
  portal: string;
  portalName: string;
  key: string;
  label: string;
  group: string;
  hint: string | null;
}

type SectorScope = 'Manufacturing' | 'Services' | 'Both';
const SECTOR_SCOPES: SectorScope[] = ['Manufacturing', 'Services', 'Both'];

interface Account {
  userId: string;
  userName: string | null;
  /** The login type (AccountType.roleId): the API's `typeId` when it sends one. */
  roleId: number;
  typeId?: number;
  email: string | null;
  mobileNo: string | null;
  stateCode: string | null;
  isActive: boolean | null;
  /** The scope (migration 0057); null / empty = no limit. */
  sectorActivity?: string | null;
  levels?: string[];
  states?: string[];
  /** Dashboard Admin: the ticked "{portal}:{key}" screens; null = every screen. */
  screens?: string[] | null;
  /** MSME DFO: district codes among its states. */
  districts?: string[];
  /** 2026-12-03: a Master Admin type given the TAT dashboard; the dashboards' states (empty = all India). */
  tatDashboard?: boolean;
  dashboardStates?: string[];
  /** 2026-12-03 (approved MIS module): a Master Admin type given the MIS dashboard / the editing of its targets. */
  misDashboard?: boolean;
  misEdit?: boolean;
  /** 2026-12-09 (the user: "Feedback and rating is missing"): a Master Admin type given the units' feedback / the ratings, view only. */
  feedbackView?: boolean;
  ratingsView?: boolean;
  /** 2026-12-09 (approved Financial dashboard): a Master Admin type given the Financial dashboard (its module's tab, on its own portal). */
  financialDashboard?: boolean;
  /** 2026-12-11: a Ministry login's / an MSME DFO's Financial dashboard tabs (never set = every tab). */
  financialTabs?: string[] | null;
}

interface AccountsResponse {
  types: AccountType[];
  states: { code: string; name: string }[];
  accounts: Account[];
  levels?: { code: string; name: string }[];
  screens?: ScreenOption[];
  /** 0157: blocked logins' end days by user ID; a blocked login missing here is blocked permanently. */
  blockEnds?: Record<string, string>;
}

interface AccountForm {
  userId: string;
  roleId: number | null;
  userName: string;
  email: string;
  mobileNo: string;
  stateCode: string;
  sectorActivity: SectorScope;
  levels: string[];
  states: string[];
  screens: string[];
  /** MSME DFO: district codes, and its NEFT lists ('main' Financial Assistance, 'consultancy' Handholding). */
  districts: string[];
  neftLists: string[];
  tatDashboard: boolean;
  dashboardStates: string[];
  misDashboard: boolean;
  misEdit: boolean;
  feedbackView: boolean;
  ratingsView: boolean;
  financialDashboard: boolean;
  financialTabs: string[];
}

const API = '/api/staff/accounts';
/** The Master Admin's NEFT Admins (2026-11-07): this page's `data.mode` 'neft' (Neft/NeftAdminsController). */
const NEFT_API = '/api/staff/neft-admins';

/** What each login type opens (the staff menu's roles), shown on its card in the pop-up; '' for another type. */
function typeHintOf(roleId: number): string {
  switch (roleId) {
    case 7: return t('staff.userManagement.typeHint.masterAdmin', 'Agencies, assessors and the assessment work.');
    case 107: return t('staff.userManagement.typeHint.incentivesMasterAdmin', 'The incentives only: Financial Assistance, scheme applications, verification agencies, API incentives and its dashboard.');
    case 8: return t('staff.userManagement.typeHint.ministry', 'The Ministry of MSME: dashboards and reports.');
    case 6: return t('staff.userManagement.typeHint.dfo', 'Financial Assistance and Handholding NEFT of its states and districts.');
    case 10: return t('staff.userManagement.typeHint.dashboardAdmin', 'Dashboards and the screens you tick below, on the three portals.');
    case 11: return t('staff.userManagement.typeHint.role11', 'Dashboards, financial support and reports.');
    case 17: return t('staff.userManagement.typeHint.role17', 'Dashboards: registered MSMEs and their history.');
    default: return '';
  }
}

/**
 * Admin → User Management (new in V4): the Master Admin, Ministry, MSME DFO and dashboard logins of this portal. The
 * password is generated and mailed to the user; Reset Password mails a new one. V4 layout: tiles with the active and
 * blocked logins (a click filters), pill tabs per login type with their counts and a search box, a user column with
 * initials, the login type with its state under it, contact with icons, a card per login on phones, a confirmation before
 * Block and Reset Password, and the pop-up with a choice card per login type.
 */
/**
 * 2026-11-21 (UI audit F5): the checks of the NEFT admin API (NeftAdminsController.Validate), made in the browser so each field is
 * marked before anything is sent: the name, a valid e-mail, a 10 digit mobile number and, for a new login, a User ID of 4 to 50
 * letters and digits.
 */
export function neftFieldErrors(f: { userName: string; email: string; mobileNo: string; userId: string }, adding: boolean): Record<string, string> {
  const out: Record<string, string> = {};
  if (!f.userName?.trim()) out['userName'] = t('staff.neftAdmins.form.nameError', 'Please enter the name.');
  if (!/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(f.email?.trim() ?? '')) out['email'] = t('staff.neftAdmins.form.emailError', 'Please enter a valid e-mail address.');
  if (!/^\d{10}$/.test(f.mobileNo?.trim() ?? '')) out['mobileNo'] = t('staff.neftAdmins.form.mobileError', 'Please enter a valid 10 digit mobile number.');
  if (adding && !/^[A-Za-z0-9]{4,50}$/.test(f.userId?.trim() ?? '')) out['userId'] = t('staff.neftAdmins.form.userIdError', 'Please enter a User ID of 4 to 50 letters and digits.');
  return out;
}

@Component({
  selector: 'zed-staff-accounts',
  imports: [FormsModule, PagerComponent, PortalSwitchComponent, MultiSelect, ReasonDialog, PageHead, ListCounts, RowMenu, ConfirmDialog, TestRecordTick, TextPipe, FeedbackAccessPanel],
  template: `
    @if (neft) {
      <!-- 2026-11-17 (approved staff-07): the page head with the main action, the counts, an empty state, the list with a row menu. -->
      <zed-page-head [crumbs]="crumbs()" [title]="'NEFT Admins' | t: 'staff.neftAdmins.title'"
                     [subtitle]="'The national NEFT desk: one login for NEFT reimbursements of every state, financial assistance and Technology Upgradation.' | t: 'staff.neftAdmins.subtitle'">
        <button type="button" class="btn btn-primary" (click)="add()">{{ '+ Add NEFT admin' | t: 'staff.neftAdmins.addButton' }}</button>
      </zed-page-head>
    } @else {
      <div class="page-head">
        <div>
          <h3 class="registration-title">{{ 'User Management' | t: 'staff.userManagement.title' }}</h3>
          <p class="page-sub">{{ 'Master Admin, Ministry, MSME DFO and dashboard logins; the password is generated and e-mailed to the user.' | t: 'staff.userManagement.subtitle' }}</p>
        </div>
        <div class="page-actions">
          <!-- 2026-12-11 (approved mock-up): which of this portal's agencies and people see their own feedback and ratings. -->
          <button type="button" class="btn btn-secondary" (click)="feedbackAccess.set(true)">{{ 'Feedback and ratings' | t: 'staff.userManagement.feedbackAccess.button' }}</button>
          <button type="button" class="btn btn-primary" (click)="add()">{{ '+ Add Login' | t: 'staff.userManagement.addButton' }}</button>
        </div>
      </div>
      <!-- One Admin (V4): the portal whose settings these are (each portal has its own logins). -->
      <zed-portal-switch />
      @if (feedbackAccess()) { <zed-feedback-access (closed)="feedbackAccess.set(false)" /> }
    }
    @if (error()) {
      <div class="alert alert-danger" role="alert">{{ error() }}</div>
    }
    <!-- All, active and blocked logins (of the chosen login type); a click filters. 2026-11-17: the shared count tiles. -->
    <zed-list-counts [counts]="tiles()" [selected]="status()" [label]="neft ? ('NEFT Admin logins by status' | t: 'staff.neftAdmins.countsLabel') : ('Logins by status' | t: 'staff.userManagement.countsLabel')" (pick)="pickStatus($event.key)" />
    @if (neft && loaded() && !accounts().length) {
      <section class="zed-card nf-empty" aria-labelledby="nf-empty-title">
        <span class="nf-icon nf-big" aria-hidden="true"><svg viewBox="0 0 24 24"><path [attr.d]="bankIcon" /></svg></span>
        <h4 id="nf-empty-title">{{ 'No NEFT desk logins yet' | t: 'staff.neftAdmins.empty.title' }}</h4>
        <p>{{ 'Add the first login. The login details are e-mailed to the user.' | t: 'staff.neftAdmins.empty.text' }}</p>
        <!-- 2026-11-18 (the user: staff pages 'not aligned with SVG files'): a 200 x 42 button; each step on one line, as staff-07. -->
        <button type="button" class="btn btn-primary nf-first" (click)="add()">{{ '+ Add the first login' | t: 'staff.neftAdmins.empty.addButton' }}</button>
        <ol class="nf-steps">
          <li><b>{{ '1 Add the login' | t: 'staff.neftAdmins.empty.step1' }}</b><small>{{ 'Name, e-mail and mobile of the NEFT desk user.' | t: 'staff.neftAdmins.empty.step1Note' }}</small></li>
          <li><b>{{ '2 Login details are e-mailed' | t: 'staff.neftAdmins.empty.step2' }}</b><small>{{ 'You never see or set the password.' | t: 'staff.neftAdmins.empty.step2Note' }}</small></li>
          <li><b>{{ '3 One desk for every state' | t: 'staff.neftAdmins.empty.step3' }}</b><small>{{ 'Reimbursements, financial assistance and Technology Upgradation.' | t: 'staff.neftAdmins.empty.step3Note' }}</small></li>
        </ol>
      </section>
    } @else {
    <div class="zed-card acc-list">
      @if (!neft) {
        <div class="acc-tabs" role="tablist" [attr.aria-label]="'Login types' | t: 'staff.userManagement.tabs.aria'">
          <button type="button" role="tab" class="acc-tab" [class.active]="!filter()" [attr.aria-selected]="!filter()" (click)="filter.set(0)">
            {{ 'All login types' | t: 'staff.userManagement.tabs.all' }} <span class="tab-count">{{ accounts().length }}</span>
          </button>
          @for (ty of types(); track ty.roleId) {
            <button type="button" role="tab" class="acc-tab" [class.active]="filter() === ty.roleId" [attr.aria-selected]="filter() === ty.roleId" (click)="filter.set(ty.roleId)">
              {{ ty.label }} <span class="tab-count">{{ countOf(ty.roleId) }}</span>
            </button>
          }
        </div>
      }
      <div class="acc-toolbar">
        <input id="acc-search" type="search" class="form-control acc-search" [placeholder]="'Search user ID, name, e-mail or mobile' | t: 'staff.userManagement.search.placeholder'" [attr.aria-label]="'Search logins' | t: 'staff.userManagement.search.aria'"
               [ngModel]="search()" (ngModelChange)="search.set($event)" />
        <span class="muted acc-showing">{{ status() === 'all' ? ('{shown} of {total} logins' | t: 'staff.userManagement.showing' : { shown: shown().length, total: accounts().length })
          : status() === 'active' ? ('{shown} of {total} logins · active only' | t: 'staff.userManagement.showingActive' : { shown: shown().length, total: accounts().length })
          : ('{shown} of {total} logins · blocked only' | t: 'staff.userManagement.showingBlocked' : { shown: shown().length, total: accounts().length }) }}</span>
      </div>
      <div class="table-responsive">
        <table class="table table-zed acc-table">
          <thead>
            <tr>
              <th>{{ 'User' | t: 'staff.userManagement.column.user' }}</th>@if (!neft) {<th class="text-center">{{ 'Login Type' | t: 'staff.userManagement.column.type' }}</th>}<th>{{ 'Contact' | t: 'staff.userManagement.column.contact' }}</th>
              <th class="text-center acc-status-head">{{ 'Status' | t: 'staff.userManagement.column.status' }}</th><th class="text-center acc-actions-head">{{ 'Actions' | t: 'staff.userManagement.column.actions' }}</th>
            </tr>
          </thead>
          <tbody>
            @for (a of view.page(); track a.userId + a.roleId) {
              <tr [class.is-blocked]="!a.isActive">
                <td>
                  <div class="acc-user">
                    <span class="acc-avatar" aria-hidden="true">{{ initials(a) }}</span>
                    <span class="acc-who">
                      <span class="acc-name">{{ a.userName || '—' }}</span>
                      <span class="acc-id">{{ a.userId }}</span>
                    </span>
                    <span class="status-badge bd-chip acc-badge-phone" [class.is-active]="a.isActive" [class.is-rejected]="!a.isActive">{{ a.isActive ? ('Active' | t: 'staff.userManagement.row.active') : blockedLabel(blockEnds()[a.userId]) }}</span>
                  </div>
                </td>
                @if (!neft) {
                  <td class="text-center acc-type-cell" [attr.data-label]="'Login Type' | t: 'staff.userManagement.column.type'">
                    <span class="zed-chip">{{ typeLabel(a.roleId) }}</span>
                    @if (stateName(a.stateCode); as s) { <span class="acc-state">{{ s }}</span> }
                    @if (scopeText(a); as sc) { <span class="acc-state acc-scope" [title]="'Scope of this login' | t: 'staff.userManagement.row.scopeTooltip'">{{ sc }}</span> }
                  </td>
                }
                <!-- 2026-11-18 (the user): the mobile and e-mail in full on every list (never masked); a long e-mail is cut with "…" and its tooltip. -->
                <td class="acc-contact" [attr.data-label]="'Contact' | t: 'staff.userManagement.column.contact'">
                  @if (a.mobileNo) {
                    <span class="acc-mobile"><svg viewBox="0 0 16 16" aria-hidden="true"><path d="M4.5 1.5h2l1 3-1.5 1a8 8 0 0 0 4.5 4.5l1-1.5 3 1v2a1.5 1.5 0 0 1-1.5 1.5A11.5 11.5 0 0 1 3 3a1.5 1.5 0 0 1 1.5-1.5z"/></svg>{{ a.mobileNo }}</span>
                  } @else {
                    <span class="acc-mobile"><svg viewBox="0 0 16 16" aria-hidden="true"><path d="M4.5 1.5h2l1 3-1.5 1a8 8 0 0 0 4.5 4.5l1-1.5 3 1v2a1.5 1.5 0 0 1-1.5 1.5A11.5 11.5 0 0 1 3 3a1.5 1.5 0 0 1 1.5-1.5z"/></svg><span class="no-mobile">{{ 'Mobile not saved' | t: 'staff.userManagement.row.noMobile' }}</span></span>
                  }
                  @if (a.email) {
                    <span class="acc-mail" [title]="a.email"><svg viewBox="0 0 16 16" aria-hidden="true"><path d="M2 3.5h12v9H2z M2 4l6 4.5L14 4"/></svg><span class="acc-txt">{{ a.email }}</span></span>
                  }
                </td>
                <td class="text-center acc-status-cell"><span class="status-badge bd-chip" [class.is-active]="a.isActive" [class.is-rejected]="!a.isActive">{{ a.isActive ? ('Active' | t: 'staff.userManagement.row.active') : blockedLabel(blockEnds()[a.userId]) }}</span></td>
                <td class="text-center acc-actions-cell">
                  <div class="row-actions justify-content-center">
                    <button type="button" class="btn btn-outline-primary" (click)="edit(a)">{{ 'Edit' | t: 'staff.userManagement.row.editButton' }}</button>
                    @if (neft) {
                      <zed-row-menu [items]="menuOf(a)" [label]="'More actions for {name}' | t: 'staff.neftAdmins.row.menuAria' : { name: a.userName || a.userId }" (picked)="picked(a, $event)" />
                    } @else if (a.isActive) {
                      <button type="button" class="btn btn-outline-primary" [disabled]="busy()" (click)="act(a, 'reset-password')">{{ 'Reset Password' | t: 'staff.userManagement.row.resetButton' }}</button>
                      <button type="button" class="btn btn-outline-danger" [disabled]="busy()" (click)="act(a, 'block')">{{ 'Block' | t: 'staff.userManagement.row.blockButton' }}</button>
                    } @else {
                      <button type="button" class="btn btn-primary" [disabled]="busy()" (click)="act(a, 'unblock')">{{ 'Unblock' | t: 'staff.userManagement.row.unblockButton' }}</button>
                    }
                  </div>
                </td>
              </tr>
            } @empty {
              @if (!busy()) {
                <tr class="empty-row">
                  <td [attr.colspan]="neft ? 4 : 5" style="padding: 0">
                    <div class="no-data acc-empty">
                      @if (search() || filter() || status() !== 'all') {
                        {{ 'No login matches the filters.' | t: 'staff.userManagement.noMatch' }}
                        <button type="button" class="btn btn-link p-0 ms-1" (click)="clearFilters()">{{ 'Show all logins' | t: 'staff.userManagement.showAllButton' }}</button>
                      } @else {
                        {{ 'No logins yet.' | t: 'staff.userManagement.empty' }}
                        <button type="button" class="btn btn-link p-0 ms-1" (click)="add()">{{ 'Add the first login' | t: 'staff.userManagement.emptyAddButton' }}</button>
                      }
                    </div>
                  </td>
                </tr>
              }
            }
          </tbody>
        </table>
      </div>
      <zed-pager [pager]="view" />
    </div>
    }

    @if (neft && form(); as f) {
      <!-- 2026-11-17 (approved popup-11): a short pop-up; it says what happens after saving.
           2026-11-18 (the user: staff pages 'not aligned with SVG files'): 560px, a white head with a grey square close button,
           Name and E-mail on full rows, Mobile number beside Login type, the User ID the API needs on its own row, a two-line
           note, 40px buttons. Mobile stays required: the NEFT Admin API refuses a login without a valid mobile number. -->
      <div class="modal d-block" tabindex="-1" role="dialog" aria-modal="true" aria-labelledby="account-title">
        <div class="modal-dialog modal-popup acc-dialog nf-dialog">
          <div class="modal-content acc-content">
            <div class="modal-header nf-head">
              <span class="nf-icon" aria-hidden="true"><svg viewBox="0 0 24 24"><path [attr.d]="bankIcon" /></svg></span>
              <div>
                <h3 class="registration-title m-0" id="account-title">{{ editing() ? ('Edit NEFT admin' | t: 'staff.neftAdmins.form.editTitle') : ('Add NEFT admin' | t: 'staff.neftAdmins.form.addTitle') }}</h3>
                <small class="nf-sub">{{ editing() ? ('{id} · the national NEFT desk' | t: 'staff.neftAdmins.form.editSub' : { id: editing() }) : ('One login for the national NEFT desk.' | t: 'staff.neftAdmins.form.addSub') }}</small>
              </div>
              <button type="button" class="nf-x" [attr.aria-label]="'Close' | t: 'staff.neftAdmins.form.closeAria'" (click)="close()"><svg viewBox="0 0 24 24" aria-hidden="true"><path d="M18 6L6 18 M6 6l12 12" /></svg></button>
            </div>
            <form class="acc-form" (ngSubmit)="save()" novalidate>
              <div class="modal-body acc-body">
                <div class="acc-fields">
                  <div class="acc-field nf-wide">
                    <label for="acc-name">{{ 'Name' | t: 'staff.neftAdmins.form.nameLabel' }}<span class="req">*</span></label>
                    <input class="form-control" id="acc-name" name="userName" maxlength="100" [placeholder]="'Full name' | t: 'staff.neftAdmins.form.namePlaceholder'" [ngModel]="f.userName" (ngModelChange)="patch('userName', $event)"
                           [class.is-invalid]="!!fieldErrors()['userName']" [attr.aria-invalid]="!!fieldErrors()['userName']" />
                    @if (fieldErrors()['userName']; as e) { <div class="invalid-feedback d-block">{{ e }}</div> }
                  </div>
                  <div class="acc-field nf-wide">
                    <label for="acc-email">{{ 'E-mail' | t: 'staff.neftAdmins.form.emailLabel' }}<span class="req">*</span></label>
                    <input class="form-control" id="acc-email" name="email" type="email" maxlength="100" [placeholder]="'name@organisation.in' | t: 'staff.neftAdmins.form.emailPlaceholder'" [ngModel]="f.email" (ngModelChange)="patch('email', $event)"
                           [class.is-invalid]="!!fieldErrors()['email']" [attr.aria-invalid]="!!fieldErrors()['email']" />
                    @if (fieldErrors()['email']; as e) { <div class="invalid-feedback d-block">{{ e }}</div> }
                  </div>
                  <div class="acc-field">
                    <label for="acc-mobile">{{ 'Mobile number' | t: 'staff.neftAdmins.form.mobileLabel' }}<span class="req">*</span></label>
                    <input class="form-control" id="acc-mobile" name="mobileNo" maxlength="10" inputmode="numeric" [placeholder]="'10 digits' | t: 'staff.neftAdmins.form.mobilePlaceholder'" [ngModel]="f.mobileNo" (ngModelChange)="patch('mobileNo', $event)"
                           [class.is-invalid]="!!fieldErrors()['mobileNo']" [attr.aria-invalid]="!!fieldErrors()['mobileNo']" />
                    @if (fieldErrors()['mobileNo']; as e) { <div class="invalid-feedback d-block">{{ e }}</div> }
                  </div>
                  <div class="acc-field">
                    <label class="nf-quiet" for="nf-type">{{ 'Login type' | t: 'staff.neftAdmins.form.typeLabel' }}</label>
                    <select class="form-select" id="nf-type" name="nfType" disabled><option>{{ typeLabel(f.roleId ?? 0) }}</option></select>
                  </div>
                  @if (!editing()) {
                    <div class="acc-field nf-wide">
                      <label for="acc-id">{{ 'User ID' | t: 'staff.neftAdmins.form.userIdLabel' }}<span class="req">*</span></label>
                      <input class="form-control" id="acc-id" name="userId" maxlength="50" autocomplete="off" [placeholder]="'4 to 50 letters and digits' | t: 'staff.neftAdmins.form.userIdPlaceholder'"
                             [ngModel]="f.userId" (ngModelChange)="patch('userId', $event)" [class.is-invalid]="!!fieldErrors()['userId']" [attr.aria-invalid]="!!fieldErrors()['userId']" />
                      @if (fieldErrors()['userId']; as e) { <div class="invalid-feedback d-block">{{ e }}</div> }
                    </div>
                  }
                </div>
                @if (!editing()) {
                  <p class="nf-note"><svg viewBox="0 0 16 16" aria-hidden="true"><path d="M2 3.5h12v9H2z M2 4l6 4.5L14 4"/></svg>
                    <span>{{ 'The login details are e-mailed to this address; you never see or set the password. The user signs in with the User ID above.' | t: 'staff.neftAdmins.form.note' }}</span></p>
                }
                @if (formError()) { <div class="alert alert-danger mt-3 mb-0" role="alert">{{ formError() }}</div> }
              </div>
              <div class="modal-footer acc-foot nf-foot">
                <span class="acc-foot-actions">
                  <button type="button" class="btn btn-default" (click)="close()">{{ 'Cancel' | t: 'staff.neftAdmins.form.cancelButton' }}</button>
                  <button type="submit" class="btn btn-primary" [disabled]="busy()">{{ editing() ? ('Save changes' | t: 'staff.neftAdmins.form.saveButton') : ('Add NEFT admin' | t: 'staff.neftAdmins.form.addButton') }}</button>
                </span>
              </div>
            </form>
          </div>
        </div>
      </div>
      <div class="modal-backdrop show"></div>
    } @else if (form(); as f) {
      <div class="modal d-block" tabindex="-1" role="dialog" aria-modal="true" aria-labelledby="account-title">
        <!-- 2026-11-15 (design approved): a wide pop-up, dark title bar, numbered sections side by side, a fixed save bar. -->
        <div class="modal-dialog modal-popup acc-dialog" [class.acc-wide]="scopeType() || screensType()">
          <div class="modal-content acc-content">
            <div class="modal-header acc-head">
              <div>
                <h3 class="registration-title m-0" id="account-title">{{ editing() ? ('Edit Login {id}' | t: 'staff.userManagement.form.editTitle' : { id: editing() }) : ('Add Login' | t: 'staff.userManagement.form.addTitle') }}</h3>
                <small class="acc-head-sub">{{ editing() ? typeLabel(f.roleId ?? 0) : ('The password is made and e-mailed to the user' | t: 'staff.userManagement.form.addSub') }}</small>
              </div>
              <button type="button" class="btn-close btn-close-white" [attr.aria-label]="'Close' | t: 'staff.userManagement.form.closeAria'" (click)="close()"></button>
            </div>
            <form class="acc-form" (ngSubmit)="save()" novalidate>
              <div class="modal-body acc-body">
                <div class="acc-cols" [class.has-side]="scopeType() || screensType()">
                <div class="acc-main">
                <section class="acc-card">
                <h4 class="acc-section" id="acc-type-head"><span class="acc-num">1</span>{{ 'Login type' | t: 'staff.userManagement.form.typeTitle' }}@if (!editing()) {<span class="req">*</span>}</h4>
                @if (editing()) {
                  <div class="acc-type-fixed">
                    <span class="zed-chip">{{ typeLabel(f.roleId ?? 0) }}</span>
                    <small class="muted">{{ 'The login type of a saved login cannot be changed.' | t: 'staff.userManagement.form.typeFixedNote' }}</small>
                  </div>
                } @else {
                  <div class="acc-types" role="radiogroup" aria-labelledby="acc-type-head">
                    @for (ty of addableTypes(); track ty.roleId) {
                      <label class="choice-card" [class.active]="f.roleId === ty.roleId" [for]="'acc-type-' + ty.roleId">
                        <input type="radio" class="form-check-input" name="roleId" [id]="'acc-type-' + ty.roleId" [value]="ty.roleId"
                               [checked]="f.roleId === ty.roleId" (change)="patch('roleId', ty.roleId)" />
                        <span><strong>{{ ty.label }}</strong>
                          @if (typeHint(ty); as h) { <small class="muted d-block">{{ h }}</small> }
                        </span>
                      </label>
                    }
                  </div>
                }
                </section>
                <section class="acc-card">
                <h4 class="acc-section"><span class="acc-num">2</span>{{ 'Details' | t: 'staff.userManagement.form.detailsTitle' }}</h4>
                <div class="acc-fields">
                  @if (!editing()) {
                    <div class="acc-field">
                      <label for="acc-id">{{ 'User ID' | t: 'staff.userManagement.form.userIdLabel' }}<span class="req">*</span></label>
                      <input class="form-control" id="acc-id" name="userId" maxlength="50" autocomplete="off" [ngModel]="f.userId" (ngModelChange)="patch('userId', $event)" />
                    </div>
                  }
                  <div class="acc-field">
                    <label for="acc-name">{{ 'Name' | t: 'staff.userManagement.form.nameLabel' }}<span class="req">*</span></label>
                    <input class="form-control" id="acc-name" name="userName" maxlength="100" [ngModel]="f.userName" (ngModelChange)="patch('userName', $event)" />
                  </div>
                  <div class="acc-field">
                    <label for="acc-email">{{ 'Email' | t: 'staff.userManagement.form.emailLabel' }}<span class="req">*</span></label>
                    <input class="form-control" id="acc-email" name="email" type="email" maxlength="100" [ngModel]="f.email" (ngModelChange)="patch('email', $event)" />
                  </div>
                  <div class="acc-field">
                    <label for="acc-mobile">{{ 'Mobile number' | t: 'staff.userManagement.form.mobileLabel' }}<span class="req">*</span></label>
                    <input class="form-control" id="acc-mobile" name="mobileNo" maxlength="10" inputmode="numeric" [ngModel]="f.mobileNo" (ngModelChange)="patch('mobileNo', $event)" />
                  </div>
                  @if (needsState()) {
                    <div class="acc-field">
                      <label for="acc-state">{{ 'State' | t: 'staff.userManagement.form.stateLabel' }}<span class="req">*</span></label>
                      <select class="form-select" id="acc-state" name="stateCode" [ngModel]="f.stateCode" (ngModelChange)="patch('stateCode', $event)">
                        <option value="">{{ 'Select' | t: 'staff.userManagement.form.statePlaceholder' }}</option>
                        @for (s of states(); track s.code) { <option [value]="s.code">{{ s.name }}</option> }
                      </select>
                      <small class="text-muted">{{ 'The MSME DFO sees the NEFT transactions of this state.' | t: 'staff.userManagement.form.stateNote' }}</small>
                    </div>
                  }
                </div>
                @if (!editing()) {
                  <small class="text-muted d-block mt-2">{{ 'User ID: 4 to 50 letters and digits, e.g. MINISTRY01.' | t: 'staff.userManagement.form.userIdNote' }}</small>
                }
                </section>
                </div>
                @if (scopeType() || screensType()) {
                <div class="acc-side">
                @if (screensType()) {
                  <!-- 2026-11-07 (design approved): the Dashboard Admin's screens, per portal. -->
                  <section class="acc-scope-box acc-screens" aria-labelledby="acc-screens-head">
                    <div class="acc-scope-top">
                      <h4 class="acc-section m-0" id="acc-screens-head"><span class="acc-num">3</span>{{ 'Screens this login can open' | t: 'staff.userManagement.form.screensTitle' }}</h4>
                      <span class="acc-screens-links">
                        <button type="button" class="btn btn-link p-0" (click)="setAllScreens(true)">{{ 'Select all' | t: 'staff.userManagement.form.screensAllButton' }}</button> ·
                        <button type="button" class="btn btn-link p-0" (click)="setAllScreens(false)">{{ 'Clear' | t: 'staff.userManagement.form.screensClearButton' }}</button>
                      </span>
                    </div>
                    @for (p of screenPortals(); track p.portal) {
                      <div class="acc-screen-portal">
                        @if (screenPortals().length > 1) { <h5 class="acc-portal-name">{{ p.name }}</h5> }
                        @for (g of p.groups; track g.name) {
                          <p class="acc-screen-group">{{ g.name }}</p>
                          <div class="acc-screen-grid">
                            @for (o of g.options; track o.key) {
                              <label class="acc-screen" [class.on]="f.screens.includes(o.portal + ':' + o.key)">
                                <input type="checkbox" class="form-check-input" [name]="'acc-screen-' + o.portal + '-' + o.key"
                                       [checked]="f.screens.includes(o.portal + ':' + o.key)" (change)="toggleScreen(o.portal + ':' + o.key)" />
                                <span>{{ o.label }}@if (o.hint) { <small>{{ o.hint }}</small> }</span>
                              </label>
                            }
                          </div>
                        }
                      </div>
                    }
                    <p class="acc-scope-note">{{ "It signs in on the main portal and opens the other portals' screens from there. A change applies at the user's next sign-in." | t: 'staff.userManagement.form.screensNote' }}</p>
                  </section>
                }
                @if (scopeType(); as st) {
                  <!-- 2026-11-07 (design approved): what the login works with; the users it creates stay within it. -->
                  <section class="acc-scope-box" aria-labelledby="acc-scope-head">
                    <div class="acc-scope-top">
                      <h4 class="acc-section m-0" id="acc-scope-head"><span class="acc-num">{{ screensType() ? 4 : 3 }}</span>{{ 'Scope of this login' | t: 'staff.userManagement.form.scopeTitle' }}</h4>
                      <small class="muted">{{ 'It sees only these MSMEs, and the users it creates stay within them.' | t: 'staff.userManagement.form.scopeNote' }}</small>
                    </div>
                    <div class="acc-scope-row">
                      <span class="acc-scope-label" id="acc-sector-head">{{ 'MSME category' | t: 'staff.userManagement.form.categoryLabel' }}</span>
                      <div class="acc-seg" role="radiogroup" aria-labelledby="acc-sector-head">
                        @for (o of sectorScopes; track o) {
                          <button type="button" class="acc-seg-btn" [class.on]="f.sectorActivity === o" role="radio" [attr.aria-checked]="f.sectorActivity === o"
                                  (click)="patch('sectorActivity', o)">{{ o }}</button>
                        }
                      </div>
                    </div>
                    @if (st.hasNeftLists) {
                      <div class="acc-scope-row">
                        <span class="acc-scope-label" id="acc-lists-head">{{ 'NEFT lists' | t: 'staff.userManagement.form.neftListsLabel' }}</span>
                        <div class="acc-levels" role="group" aria-labelledby="acc-lists-head">
                          @for (l of neftListOptions(); track l.key) {
                            <label class="acc-level" [class.on]="f.neftLists.includes(l.key)">
                              <input type="checkbox" class="form-check-input" [name]="'acc-list-' + l.key" [checked]="f.neftLists.includes(l.key)" (change)="toggleNeftList(l.key)" />
                              {{ l.label }}
                            </label>
                          }
                        </div>
                      </div>
                    }
                    @if (st.hasLevels !== false) {
                    <div class="acc-scope-row">
                      <span class="acc-scope-label" id="acc-levels-head">{{ 'Certification levels' | t: 'staff.userManagement.form.levelsLabel' }}</span>
                      <div class="acc-levels" role="group" aria-labelledby="acc-levels-head">
                        @for (l of levels(); track l.code) {
                          <label class="acc-level" [class.on]="f.levels.includes(l.code)">
                            <input type="checkbox" class="form-check-input" [name]="'acc-level-' + l.code" [checked]="f.levels.includes(l.code)" (change)="toggleLevel(l.code)" />
                            {{ l.name }}
                          </label>
                        }
                      </div>
                    </div>
                    }
                    @if (st.hasStateScope) {
                      <div class="acc-scope-row acc-scope-states">
                        <span class="acc-scope-label">{{ st.hasDistricts ? ('States' | t: 'staff.userManagement.form.statesLabel') : ('Applicable states' | t: 'staff.userManagement.form.applicableStatesLabel') }}
                          <small class="muted d-block">{{ st.hasDistricts ? ('At least one' | t: 'staff.userManagement.form.statesNote') : ('None selected = every state' | t: 'staff.userManagement.form.applicableStatesNote') }}</small></span>
                        <zed-multi-select [label]="'Applicable states' | t: 'staff.userManagement.form.applicableStatesLabel'" inputId="acc-states" [options]="stateOptions()" [value]="f.states"
                                          (valueChange)="setStates($event)" />
                      </div>
                    }
                    @if (st.hasDistricts && f.states.length) {
                      <div class="acc-scope-row acc-scope-districts">
                        <span class="acc-scope-label">{{ 'Districts' | t: 'staff.userManagement.form.districtsLabel' }}<small class="muted d-block">{{ 'None selected = every district of the states' | t: 'staff.userManagement.form.districtsNote' }}</small></span>
                        <div>
                          @for (g of districtGroups(); track g.stateCode) {
                            @if (f.states.includes(g.stateCode)) {
                              <p class="acc-screen-group">{{ g.stateName }}</p>
                              <zed-multi-select [label]="'Districts of {state}' | t: 'staff.userManagement.form.districtsAria' : { state: g.stateName }" [options]="districtOptions(g)" [value]="f.districts"
                                                (valueChange)="setDistricts(g, $event)" />
                            }
                          } @empty {
                            <small class="muted">{{ 'Loading the districts…' | t: 'staff.userManagement.form.districtsLoading' }}</small>
                          }
                        </div>
                      </div>
                    }
                    <p class="acc-scope-note">{{ st.hasDistricts ? ('One login: Financial Assistance on ZED Certification, Technology Upgradation on Handholding (a switch on its NEFT pages).' | t: 'staff.userManagement.form.dfoNote') : ('Both, every level and every state = no limit.' | t: 'staff.userManagement.form.noLimitNote') }}</p>
                  </section>
                }
                @if (dashboardType(); as dt) {
                  <!-- 2026-12-03 (approved TAT dashboard): the TAT dashboard (Master Admin types) and the dashboards' states. -->
                  <section class="acc-scope-box" aria-labelledby="acc-dash-head" data-dashboards>
                    <div class="acc-scope-top">
                      <h4 class="acc-section m-0" id="acc-dash-head"><span class="acc-num">{{ screensType() ? 5 : 4 }}</span>{{ 'Dashboards' | t: 'staff.userManagement.form.dashboardsTitle' }}</h4>
                    </div>
                    @if (dt.hasTatDashboard) {
                      <div class="acc-scope-row">
                        <span class="acc-scope-label">{{ 'TAT dashboard' | t: 'staff.userManagement.form.tatDashboardLabel' }}</span>
                        <label class="acc-level" [class.on]="f.tatDashboard">
                          <input type="checkbox" class="form-check-input" name="acc-tat-dashboard" [checked]="f.tatDashboard" (change)="patch('tatDashboard', !f.tatDashboard)" />
                          {{ 'Can open the TAT dashboard' | t: 'staff.userManagement.form.tatDashboardTick' }}
                        </label>
                      </div>
                      <!-- 2026-12-03 (approved MIS module): the MIS dashboard and the editing of its targets (Admin → MIS Targets). -->
                      <div class="acc-scope-row" data-mis-ticks>
                        <span class="acc-scope-label">{{ 'MIS dashboard' | t: 'staff.userManagement.form.misLabel' }}</span>
                        <div class="acc-levels">
                          <label class="acc-level" [class.on]="f.misDashboard">
                            <input type="checkbox" class="form-check-input" name="acc-mis-dashboard" [checked]="f.misDashboard" (change)="patch('misDashboard', !f.misDashboard)" />
                            {{ 'Can open the MIS dashboard' | t: 'staff.userManagement.form.misDashboardTick' }}
                          </label>
                          @if (!dt.noMisEdit) {
                            <label class="acc-level" [class.on]="f.misEdit">
                              <input type="checkbox" class="form-check-input" name="acc-mis-edit" [checked]="f.misEdit" (change)="patch('misEdit', !f.misEdit)" />
                              {{ 'Can edit the MIS targets' | t: 'staff.userManagement.form.misEditTick' }}
                            </label>
                          }
                        </div>
                      </div>
                      <!-- 2026-12-09 (the user): the units' feedback answers and the ratings, view only (forms, weights and allotment stay the Admin's).
                           2026-12-11 (approved mock-up): every Master Admin, each for its own module (the Consultancy / Surveillance ones too). -->
                        <div class="acc-scope-row" data-feedback-ticks>
                          <span class="acc-scope-label">{{ 'Feedback and ratings' | t: 'staff.userManagement.form.feedbackLabel' }}</span>
                          <div class="acc-levels">
                            <label class="acc-level" [class.on]="f.feedbackView">
                              <input type="checkbox" class="form-check-input" name="acc-feedback-view" [checked]="f.feedbackView" (change)="patch('feedbackView', !f.feedbackView)" />
                              {{ 'Can view the feedback answers' | t: 'staff.userManagement.form.feedbackViewTick' }}
                            </label>
                            <label class="acc-level" [class.on]="f.ratingsView">
                              <input type="checkbox" class="form-check-input" name="acc-ratings-view" [checked]="f.ratingsView" (change)="patch('ratingsView', !f.ratingsView)" />
                              {{ 'Can view the ratings' | t: 'staff.userManagement.form.ratingsViewTick' }}
                            </label>
                          </div>
                        </div>
                      <!-- 2026-12-09 (approved Financial dashboard); 2026-12-11 (module tabs): the tab of its module only (Certification, Handholding,
                           Surveillance or Incentives and schemes), on every portal. -->
                      <div class="acc-scope-row" data-financial-tick>
                        <span class="acc-scope-label">{{ 'Financial dashboard' | t: 'staff.userManagement.form.financialLabel' }}</span>
                        <label class="acc-level" [class.on]="f.financialDashboard">
                          <input type="checkbox" class="form-check-input" name="acc-financial-dashboard" [checked]="f.financialDashboard" (change)="patch('financialDashboard', !f.financialDashboard)" />
                          {{ 'Can open the Financial dashboard (its own module)' | t: 'staff.userManagement.form.financialTick' }}
                        </label>
                      </div>
                    }
                    @if (dt.hasFinancialTabs) {
                      <!-- 2026-12-11 (the user: "In case of ministry, MSME DFO. The tabs clicked and ticked should be there, like dashboard admin"). -->
                      <div class="acc-scope-row" data-financial-tabs>
                        <span class="acc-scope-label">{{ 'Financial dashboard tabs' | t: 'staff.userManagement.form.financialTabsLabel' }}
                          <small class="muted d-block">{{ 'None ticked = no Financial dashboard' | t: 'staff.userManagement.form.financialTabsNote' }}</small></span>
                        <div class="acc-levels">
                          @for (tb of financialTabOptions; track tb.key) {
                            <label class="acc-level" [class.on]="f.financialTabs.includes(tb.key)">
                              <input type="checkbox" class="form-check-input" [name]="'acc-fin-tab-' + tb.key" [checked]="f.financialTabs.includes(tb.key)" (change)="toggleFinancialTab(tb.key)" />
                              {{ tb.label() }}
                            </label>
                          }
                        </div>
                      </div>
                    }
                    @if (dt.hasDashboardStates) {
                      <div class="acc-scope-row acc-scope-states">
                        <span class="acc-scope-label">{{ 'Dashboard states' | t: 'staff.userManagement.form.dashboardStatesLabel' }}
                          <small class="muted d-block">{{ 'None selected = all India' | t: 'staff.userManagement.form.dashboardStatesNote' }}</small></span>
                        <zed-multi-select [label]="'Dashboard states' | t: 'staff.userManagement.form.dashboardStatesLabel'" inputId="acc-dash-states" [options]="stateOptions()" [value]="f.dashboardStates"
                                          (valueChange)="patch('dashboardStates', $event)" />
                      </div>
                    }
                    @if (dt.hasTatDashboard || dt.hasDashboardStates) {
                      <p class="acc-scope-note">{{ "The dashboards show only these states' cases, within the login's own scope. The Operation Admins it gives the TAT or MIS dashboard see the same." | t: 'staff.userManagement.form.dashboardsNote' }}</p>
                    } @else {
                      <p class="acc-scope-note">{{ "The Financial dashboard shows only the login's own states. A change applies at the user's next sign-in." | t: 'staff.userManagement.form.financialTabsScopeNote' }}</p>
                    }
                  </section>
                }
                </div>
                }
                </div>
                @if (editing(); as id) {
                  <!-- 2026-12-05 (Data health): the Admin's test record tick of the login (main portal's logins). -->
                  <zed-test-record-tick class="mt-3" kind="user" [id]="id" [followPortal]="true" />
                }
                @if (formError()) { <div class="alert alert-danger mt-3 mb-0" role="alert">{{ formError() }}</div> }
              </div>
              <div class="modal-footer acc-foot">
                <span class="acc-foot-note"><span class="req">*</span> {{ editing() ? ('required' | t: 'staff.userManagement.form.requiredNote') : ('required · a password is generated and e-mailed to the user' | t: 'staff.userManagement.form.requiredAddNote') }}</span>
                <span class="acc-foot-actions">
                  <button type="button" class="btn btn-default" (click)="close()">{{ 'Cancel' | t: 'staff.userManagement.form.cancelButton' }}</button>
                  <button type="submit" class="btn btn-primary" [disabled]="busy()">{{ editing() ? ('Update' | t: 'staff.userManagement.form.updateButton') : ('Save' | t: 'staff.userManagement.form.saveButton') }}</button>
                </span>
              </div>
            </form>
          </div>
        </div>
      </div>
      <div class="modal-backdrop show"></div>
    }
    @if (reasonAsk(); as r) {
      <zed-reason-dialog [ask]="r" [busy]="busy()" [failed]="reasonError()" (decided)="blockOrUnblock(r, $event.reason, $event.block)" (cancel)="reasonAsk.set(null)" />
    }
    @if (pending(); as p) {
      <zed-confirm-dialog [ask]="p.ask" [busy]="busy()" [failed]="reasonError()" (decided)="confirmed(p, $event.reason, $event.block)" (cancel)="pending.set(null)" />
    }
    @if (busy()) {
      <div class="loadingdiv"><div class="loader"></div></div>
    }
  `,
  styleUrl: './accounts-neft.css',
  styles: `
    .acc-list { padding: 16px; }
    .acc-tabs { display: flex; flex-wrap: wrap; gap: 8px; margin-bottom: 14px; }
    .acc-tab { display: inline-flex; align-items: center; gap: 8px; padding: 6px 16px; border-radius: 6px; border: 1px solid var(--zt-soft, #d9eef0); background: var(--zt-soft, #d9eef0);
      color: var(--zt-ink, #174a4e); font-weight: 600; font-size: 14px; cursor: pointer; white-space: nowrap; }
    .acc-tab:hover { background: var(--zt-soft-2, #c5e5e8); border-color: #45a5ad; }
    .acc-tab.active { background: var(--zt-dark, #23656b); border-color: var(--zt-dark, #23656b); color: #fff; }
    .tab-count { font-size: 12px; background: rgba(255,255,255,.25); border-radius: 10px; padding: 0 8px; }
    .acc-tab:not(.active) .tab-count { background: #eef6f6; color: #23474a; }
    .acc-toolbar { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 8px 16px; margin-bottom: 12px; }
    .acc-search { flex: 1 1 260px; max-width: 420px; }
    .acc-showing { font-size: 13px; }
    .acc-table { margin-bottom: 8px; }
    .acc-table td { vertical-align: middle; }
    .acc-table tbody tr:hover td { background: var(--zt-pale, #f7fbfb); }
    .acc-table tr.is-blocked td { background: #fbf7f7; }
    .acc-user { display: flex; align-items: center; gap: 12px; min-width: 200px; }
    .acc-who { min-width: 0; }
    .acc-avatar { flex: 0 0 38px; width: 38px; height: 38px; border-radius: 50%; display: inline-flex; align-items: center; justify-content: center;
      color: #fff; background: linear-gradient(135deg, #45a5ad, #23474a); font-weight: 700; font-size: 13px; letter-spacing: .03em; }
    tr.is-blocked .acc-avatar { background: #f3e9e9; color: #9b4a4a; }
    .acc-name { display: block; font-weight: 600; color: #232527; overflow-wrap: break-word; }
    .acc-id { display: block; font-size: 12px; color: #6b7f80; letter-spacing: .3px; }
    /* Phones only (the Status column is hidden there): one status per row. */
    .acc-user .acc-badge-phone { display: none !important; }
    .acc-table .status-badge { white-space: nowrap; overflow-wrap: normal; }
    .acc-status-head { width: 110px; }
    .acc-actions-head, .acc-actions-cell { width: 1%; white-space: nowrap; }
    .acc-type-cell .zed-chip { margin: 0; }
    .acc-state { display: block; margin-top: 4px; font-size: 12px; color: #5f6f70; }
    .acc-contact { min-width: 220px; }
    .acc-contact span { display: flex; align-items: center; gap: 6px; line-height: 1.6; overflow-wrap: break-word; }
    .acc-contact .acc-mail { min-width: 0; }
    .acc-contact .acc-txt { display: block; min-width: 0; white-space: normal; overflow-wrap: break-word; }
    .acc-contact .acc-mail { font-size: 13px; color: #5f6f70; }
    .acc-contact svg { flex: 0 0 13px; width: 13px; height: 13px; fill: none; stroke: var(--zt-mid2, #2f7c83); stroke-width: 1.4; stroke-linejoin: round; }
    /* One row of equal-height actions (Edit, Reset Password, Block). */
    .acc-actions-cell .row-actions { flex-direction: row; flex-wrap: nowrap; align-items: center; gap: 6px; }
    .acc-empty .btn-link { font-weight: 600; }

    /* The Add / Edit login pop-up's layout (2026-11-15): styles/_v4-skin.scss, "User Management pop-up" (the size budget). */
    .acc-section { margin: 0 0 10px; font-size: 14px; font-weight: 700; color: #23474a; text-transform: none; }
    .acc-types { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 8px; }
    .choice-card { display: flex; gap: 10px; align-items: flex-start; border: 1px solid #dfe9ea; border-radius: 10px; padding: 10px 12px; margin: 0; cursor: pointer; }
    .choice-card:hover { border-color: #45a5ad; }
    .choice-card.active { border-color: #45a5ad; background: #f4fafa; box-shadow: inset 0 0 0 1px #45a5ad; }
    /* The skin makes pop-up labels bold; on these cards only the type's name is. */
    .modal .modal-popup label.choice-card { font-weight: 400; color: #232527; }
    .choice-card .form-check-input { flex: none; margin: 3px 0 0; float: none; border: 1.5px solid #6f8f92; }
    .choice-card strong { color: #23474a; }
    .acc-type-fixed { display: flex; flex-wrap: wrap; align-items: center; gap: 8px; }
    .acc-type-fixed .zed-chip { margin: 0; }
    .acc-actions-cell zed-row-menu { vertical-align: middle; }

    @media (max-width: 767.98px) {
      .acc-tabs { flex-wrap: wrap; gap: 6px; }
      .acc-tab { padding: 6px 12px; font-size: 13px; }
      .acc-search { max-width: none; }
      .acc-table { min-width: 0; }
      .acc-table thead { display: none; }
      .acc-table, .acc-table tbody, .acc-table tr, .acc-table td { display: block; width: 100%; box-sizing: border-box; }
      .acc-table tr { border: 1px solid #dfe9ea; border-radius: 12px; margin-bottom: 12px; padding: 4px 12px; overflow: hidden; }
      .acc-table tr.empty-row { border: 0; padding: 0; }
      .acc-table td { border: 0; padding: 6px 0; text-align: left !important; }
      .acc-table tr.is-blocked { background: #fbf7f7; }
      .acc-table tr.is-blocked td, .acc-table tbody tr:hover td { background: transparent; }
      .acc-table td[data-label]::before { content: attr(data-label); display: block; font-size: 12px; font-weight: 600; color: #5f6f70; margin-bottom: 2px; }
      .acc-user { min-width: 0; }
      .acc-who { flex: 1 1 auto; }
      .acc-user .acc-badge-phone { display: inline-flex !important; flex: none; }
      .acc-actions-head, .acc-actions-cell { width: 100%; white-space: normal; }
      .acc-status-cell { display: none !important; }
      .acc-contact { min-width: 0; }
      .acc-actions-cell .row-actions { flex-wrap: wrap; justify-content: flex-start !important; }
      .acc-types, .nf-steps { grid-template-columns: minmax(0, 1fr); }
    }
    .loadingdiv { position: fixed; inset: 0; background: rgba(0,0,0,.35); display: flex; align-items: center; justify-content: center; z-index: 2000; }
    /* The scope of a Master Admin / Ministry login. */
    .acc-scope { color: var(--zt-mid2, #2f7c83); }
    .acc-scope-box { margin-top: 16px; border: 1px solid #b9dfe2; background: #f5fafa; border-radius: 12px; padding: 14px 16px; }
    .acc-scope-top { display: flex; justify-content: space-between; align-items: baseline; gap: 10px; flex-wrap: wrap; margin-bottom: 4px; }
    .acc-scope-top h4 { color: #1f5c61; }
    .acc-scope-row { display: grid; grid-template-columns: 170px minmax(0, 1fr); gap: 12px; align-items: start; margin-top: 12px; }
    .acc-scope-label { font-weight: 700; font-size: 13.5px; color: #23474a; padding-top: 6px; }
    .acc-seg { display: inline-flex; justify-self: start; width: max-content; max-width: 100%; border: 1px solid #45a5ad; border-radius: 10px; overflow: hidden; }
    .acc-seg-btn { border: 0; background: var(--zt-soft, #d9eef0); color: var(--zt-ink, #174a4e); font-weight: 600; font-size: 13.5px; padding: 7px 16px; }
    .acc-seg-btn + .acc-seg-btn { border-left: 1px solid #b9dfe2; }
    .acc-seg-btn.on { background: var(--zt-dark, #23656b); color: #fff; }
    .acc-levels { display: flex; flex-wrap: wrap; gap: 8px; }
    .acc-level { display: inline-flex; align-items: center; gap: 6px; border: 1px solid #cfd9da; border-radius: 10px; padding: 6px 12px; font-size: 13.5px; background: #fff; cursor: pointer; margin: 0; }
    .acc-level.on { border-color: #45a5ad; background: #e4f3f4; color: #1f5c61; font-weight: 600; }
    .acc-level .form-check-input { margin: 0; float: none; }
    .acc-scope-note { font-size: 12.5px; color: #5f6f70; margin: 10px 0 0; }
    @media (max-width: 640px) { .acc-scope-row { grid-template-columns: minmax(0, 1fr); gap: 6px; } }
    /* The Dashboard Admin's screens. */
    .acc-screens-links { font-size: 13px; color: #8a9899; }
    .acc-screens-links .btn-link { font-size: 13px; font-weight: 600; color: var(--zt-mid2, #2f7c83); text-decoration: none; }
    .acc-screen-portal + .acc-screen-portal { margin-top: 14px; padding-top: 12px; border-top: 1px dashed #b9dfe2; }
    .acc-portal-name { font-size: 14px; font-weight: 700; color: #1f5c61; margin: 8px 0 0; }
    .acc-screen-group { font-size: 11.5px; font-weight: 700; color: #5f6f70; text-transform: uppercase; letter-spacing: .04em; margin: 10px 0 6px; }
    .acc-screen-grid { display: grid; grid-template-columns: repeat(auto-fill, minmax(220px, 1fr)); gap: 6px; }
    .acc-screen { display: flex; gap: 8px; align-items: flex-start; border: 1px solid #cfd9da; border-radius: 10px; padding: 7px 10px; font-size: 13.5px; background: #fff; cursor: pointer; margin: 0; }
    .acc-screen.on { border-color: #45a5ad; background: #e4f3f4; color: #1f5c61; font-weight: 600; }
    .acc-screen .form-check-input { margin: 3px 0 0; float: none; flex: none; }
    .acc-screen small { display: block; font-weight: 400; color: #5f6f70; font-size: 12px; }
  `,
})
export class AccountsPage {
  private readonly http = inject(HttpClient);
  /** The Master Admin's NEFT Admins page (route data mode 'neft'): the same list and pop-up, its own API. */
  protected readonly neft = inject(ActivatedRoute, { optional: true })?.snapshot.data['mode'] === 'neft';
  private readonly api = this.neft ? NEFT_API : API;
  private readonly toast = inject(ToastService);
  protected readonly crumbs = computed(() => staffCrumbs({ label: t('staff.neftAdmins.crumb', 'NEFT Admins') }));
  /** A bank (NEFT): the pop-up's and the empty state's icon. */
  protected readonly bankIcon = 'M3 10h18L12 4zM5 10v8M9.5 10v8M14.5 10v8M19 10v8M3 20.5h18';
  /** The list has loaded once (the NEFT Admins' empty state waits for it). */
  protected readonly loaded = signal(false);

  protected readonly types = signal<AccountType[]>([]);
  protected readonly states = signal<{ code: string; name: string }[]>([]);
  protected readonly accounts = signal<Account[]>([]);
  /** 0157: blocked logins' end days by user ID (absent = permanently). */
  protected readonly blockEnds = signal<Record<string, string>>({});
  protected readonly blockedLabel = blockedLabel;
  protected readonly filter = signal(0);
  protected readonly search = signal('');
  protected readonly status = signal<'all' | 'active' | 'blocked'>('all');
  protected readonly shown = computed(() => {
    const q = this.search().trim().toLowerCase();
    const status = this.status();
    return this.accounts().filter(
      (a) => (!this.filter() || a.roleId === this.filter())
        && (status === 'all' || (status === 'active') === !!a.isActive)
        && (!q || [a.userId, a.userName, a.email, a.mobileNo].some((v) => v?.toLowerCase().includes(q))),
    );
  });
  /** The tiles above the list: all, active and blocked logins of the chosen login type; a click filters by status. */
  protected readonly tiles = computed<ListCount[]>(() => {
    const ofType = this.accounts().filter((a) => !this.filter() || a.roleId === this.filter());
    const active = ofType.filter((a) => a.isActive).length;
    return [
      { key: 'all', label: t('staff.userManagement.count.all', 'All logins'), value: ofType.length },
      { key: 'active', label: t('staff.userManagement.count.active', 'Active'), value: active, tone: 'good' },
      { key: 'blocked', label: t('staff.userManagement.count.blocked', 'Blocked'), value: ofType.length - active, tone: 'bad' },
    ];
  });
  /** Paged as the old list pages (10 per page, back to page 1 when the list changes). */
  protected readonly view = new PagedView(() => this.shown());
  protected readonly form = signal<AccountForm | null>(null);
  protected readonly editing = signal<string | null>(null);
  protected readonly needsState = computed(() => this.types().find((t) => t.roleId === this.form()?.roleId)?.needsState ?? false);
  /** The chosen login type when it has a scope (Master Admin, Ministry). */
  protected readonly scopeType = computed(() => {
    const type = this.types().find((x) => x.roleId === this.form()?.roleId);
    return type?.hasScope ? type : null;
  });
  protected readonly levels = signal<{ code: string; name: string }[]>([]);
  protected readonly screenOptions = signal<ScreenOption[]>([]);
  /** The districts of the states chosen for an MSME DFO. */
  protected readonly districtGroups = signal<StateDistricts[]>([]);
  protected readonly neftListOptions = computed(() => [
    { key: 'main', label: t('staff.userManagement.form.neftList.main', 'Financial Assistance') },
    { key: 'consultancy', label: t('staff.userManagement.form.neftList.consultancy', 'Handholding (Technology Upgradation)') },
  ]);
  /** The login types the pop-up offers for a new login (a Dashboard Admin only on the main portal). */
  protected readonly addableTypes = computed(() => (this.editing() ? this.types() : this.types().filter((t) => t.canAdd !== false)));
  protected readonly screensType = computed(() => !!this.types().find((x) => x.roleId === this.form()?.roleId)?.hasScreens);
  /** 2026-12-03: the chosen type when it has the TAT dashboard tick or the dashboards' states. */
  protected readonly dashboardType = computed(() => {
    const type = this.types().find((x) => x.roleId === this.form()?.roleId);
    return type?.hasTatDashboard || type?.hasDashboardStates || type?.hasFinancialTabs ? type : null;
  });
  /** 2026-12-11: the Financial dashboard's tabs a Ministry login / an MSME DFO is ticked for. */
  protected readonly financialTabOptions = [
    { key: 'certification', label: () => t('staff.finDashboard.tab.certification', 'Certification fees and subsidy') },
    { key: 'handholding', label: () => t('staff.finDashboard.tab.handholding', 'Handholding fees and subsidy') },
    { key: 'surveillance', label: () => t('staff.finDashboard.tab.surveillance', 'Surveillance') },
    { key: 'incentives', label: () => t('staff.finDashboard.tab.incentives', 'Incentives and schemes') },
  ];

  protected toggleFinancialTab(key: string): void {
    const f = this.form();
    if (!f) return;
    const on = f.financialTabs.includes(key) ? f.financialTabs.filter((x) => x !== key) : [...f.financialTabs, key];
    this.patch('financialTabs', FINANCIAL_TABS.filter((x) => on.includes(x)));
  }

  /** The screens by portal, then by group (Dashboard tabs, Modules, Privacy). */
  protected readonly screenPortals = computed(() => {
    const byPortal = new Map<string, { portal: string; name: string; groups: { name: string; options: ScreenOption[] }[] }>();
    for (const o of this.screenOptions()) {
      const p = byPortal.get(o.portal) ?? { portal: o.portal, name: o.portalName, groups: [] };
      byPortal.set(o.portal, p);
      let g = p.groups.find((x) => x.name === o.group);
      if (!g) p.groups.push((g = { name: o.group, options: [] }));
      g.options.push(o);
    }
    return [...byPortal.values()];
  });
  protected readonly stateOptions = computed(() => this.states().map((st) => ({ value: st.code, label: st.name })));
  protected readonly sectorScopes = SECTOR_SCOPES;
  protected readonly busy = signal(false);
  /** 2026-12-11: the "Feedback and ratings" side panel (the chosen portal's people types). */
  protected readonly feedbackAccess = signal(false);
  protected readonly error = signal('');
  protected readonly formError = signal('');
  /** 2026-11-21 (UI audit F5): the NEFT admin form's own checks, by field, before anything is sent. */
  protected readonly fieldErrors = signal<Record<string, string>>({});

  constructor() {
    void this.load();
  }

  protected typeLabel(roleId: number): string {
    return this.types().find((t) => t.roleId === roleId)?.label ?? String(roleId);
  }

  /** The line under a login type in the pop-up: what the login opens. */
  protected typeHint(type: AccountType): string {
    return typeHintOf(type.roleId) || (type.needsState ? t('staff.userManagement.typeHint.oneState', 'Linked to one state.') : '');
  }

  protected countOf(roleId: number): number {
    return this.accounts().filter((a) => a.roleId === roleId).length;
  }

  /** Two letters of the name (or of the user ID) for the round badge. */
  protected initials(a: Account): string {
    const words = (a.userName ?? '').trim().split(/\s+/).filter((w) => /[A-Za-z0-9]/.test(w));
    const letters = words.length > 1 ? words[0][0] + words[words.length - 1][0] : (words[0] ?? a.userId).slice(0, 2);
    return letters.toUpperCase();
  }

  protected pickStatus(key: string | undefined): void {
    this.status.set(key === 'active' || key === 'blocked' ? key : 'all');
  }

  /** A NEFT Admin's row menu: a new password, then block (red) or unblock. */
  protected menuOf(a: Account): RowMenuItem[] {
    return a.isActive
      ? [{ key: 'reset-password', label: t('staff.neftAdmins.menu.reset', 'Send new password'), icon: 'mail' },
        { key: 'block', label: t('staff.neftAdmins.menu.block', 'Block login'), icon: 'lock', danger: true }]
      : [{ key: 'unblock', label: t('staff.neftAdmins.menu.unblock', 'Unblock login'), icon: 'unlock' }];
  }

  protected picked(a: Account, key: string): void {
    if (key === 'reset-password' || key === 'block' || key === 'unblock') this.act(a, key);
  }

  protected clearFilters(): void {
    this.filter.set(0);
    this.status.set('all');
    this.search.set('');
  }

  /** The scope under a Master Admin / Ministry login in the list ("Manufacturing · Bronze, Silver · 3 states"); empty = no limit. */
  protected scopeText(a: Account): string {
    const parts: string[] = [];
    if (a.sectorActivity === 'Manufacturing' || a.sectorActivity === 'Services') parts.push(a.sectorActivity);
    if (a.levels?.length) parts.push(a.levels.map((l) => this.levels().find((x) => x.code === l)?.name ?? l).join(', '));
    if (a.states?.length) parts.push(a.states.length === 1 ? this.stateName(a.states[0]) : t('staff.userManagement.row.statesCount', '{count} states', { count: a.states.length }));
    return parts.join(' · ');
  }

  protected toggleNeftList(key: string): void {
    const f = this.form();
    if (!f) return;
    this.patch('neftLists', f.neftLists.includes(key) ? f.neftLists.filter((x) => x !== key) : [...f.neftLists, key]);
  }

  /** The states changed: the districts of the states no longer chosen are dropped, and the new states' are loaded. */
  protected setStates(states: string[]): void {
    const f = this.form();
    if (!f) return;
    const kept = this.districtGroups().filter((g) => states.includes(g.stateCode)).flatMap((g) => g.districts.map((d) => d.code));
    this.form.set({ ...f, states, districts: f.districts.filter((d) => kept.includes(d)) });
    void this.loadDistricts(states);
  }

  protected districtOptions(g: StateDistricts): { value: string; label: string }[] {
    return g.districts.map((d) => ({ value: d.code, label: d.name }));
  }

  /** One state's multi-select changed: its districts replaced, the other states' kept. */
  protected setDistricts(g: StateDistricts, value: string[]): void {
    const f = this.form();
    if (!f) return;
    const mine = new Set(g.districts.map((d) => d.code));
    this.patch('districts', [...f.districts.filter((d) => !mine.has(d)), ...value.filter((d) => mine.has(d))]);
  }

  private async loadDistricts(states: string[]): Promise<void> {
    if (!this.types().find((t) => t.roleId === this.form()?.roleId)?.hasDistricts || !states.length) return;
    try {
      this.districtGroups.set(await firstValueFrom(this.http.get<StateDistricts[]>(`${API}/districts`, { params: { states: states.join(',') } })));
    } catch (err) {
      this.formError.set(apiErrorMessage(err));
    }
  }

  protected toggleScreen(key: string): void {
    const f = this.form();
    if (!f) return;
    this.patch('screens', f.screens.includes(key) ? f.screens.filter((x) => x !== key) : [...f.screens, key]);
  }

  /** Every screen (not the privacy option), or none. */
  protected setAllScreens(on: boolean): void {
    this.patch('screens', on ? this.defaultScreens() : []);
  }

  private defaultScreens(): string[] {
    return this.screenOptions().filter((o) => o.key !== 'hide-names').map((o) => `${o.portal}:${o.key}`);
  }

  protected toggleLevel(code: string): void {
    const f = this.form();
    if (!f) return;
    this.patch('levels', f.levels.includes(code) ? f.levels.filter((l) => l !== code) : [...f.levels, code]);
  }

  private allLevels(): string[] {
    return this.levels().map((l) => l.code);
  }

  protected stateName(code: string | null): string {
    if (code === 'ALL') return t('staff.userManagement.row.allStates', 'All states');
    return code ? (this.states().find((s) => s.code === code)?.name ?? code) : '';
  }

  protected add(): void {
    this.editing.set(null);
    this.formError.set('');
    this.form.set({
      // One login type (the NEFT Admins page): chosen already.
      userId: '', roleId: this.filter() || (this.addableTypes().length === 1 ? this.addableTypes()[0].roleId : null), userName: '', email: '', mobileNo: '', stateCode: '', sectorActivity: 'Both', levels: this.allLevels(), states: [],
      screens: this.defaultScreens(), districts: [], neftLists: ['main', 'consultancy'], tatDashboard: false, dashboardStates: [], misDashboard: false, misEdit: false, feedbackView: false, ratingsView: false, financialDashboard: false,
      financialTabs: [...FINANCIAL_TABS],
    });
  }

  protected edit(a: Account): void {
    this.editing.set(a.userId);
    this.formError.set('');
    const sector: SectorScope = a.sectorActivity === 'Manufacturing' || a.sectorActivity === 'Services' ? a.sectorActivity : 'Both';
    this.form.set({
      userId: a.userId, roleId: a.roleId, userName: a.userName ?? '', email: a.email ?? '', mobileNo: a.mobileNo ?? '', stateCode: a.stateCode ?? '',
      sectorActivity: sector, levels: a.levels?.length ? [...a.levels] : this.allLevels(), states: [...(a.states ?? [])],
      // Not set yet (a Super Admin of before): every screen.
      screens: a.screens ? [...a.screens] : this.defaultScreens(),
      districts: [...(a.districts ?? [])],
      neftLists: a.roleId === 6 ? (a.screens?.filter((x) => x.endsWith(':neft')).map((x) => x.split(':')[0]) ?? ['main']) : [],
      tatDashboard: !!a.tatDashboard, dashboardStates: [...(a.dashboardStates ?? [])], misDashboard: !!a.misDashboard, misEdit: !!a.misEdit, feedbackView: !!a.feedbackView, ratingsView: !!a.ratingsView,
      financialDashboard: !!a.financialDashboard,
      financialTabs: a.financialTabs ? [...a.financialTabs] : [...FINANCIAL_TABS],
    });
    void this.loadDistricts(a.states ?? []);
  }

  protected close(): void {
    this.form.set(null);
    this.editing.set(null);
    this.fieldErrors.set({});
  }

  protected patch<K extends keyof AccountForm>(key: K, value: AccountForm[K]): void {
    this.form.update((f) => (f ? { ...f, [key]: value } : f));
    if (this.fieldErrors()[key]) this.fieldErrors.update(({ [key]: _, ...rest }) => rest);
  }

  protected async save(): Promise<void> {
    const f = this.form();
    if (!f) return;
    const id = this.editing();
    if (this.neft) {
      const errors = neftFieldErrors(f, !id);
      this.fieldErrors.set(errors);
      if (Object.keys(errors).length) {
        this.formError.set('');
        revealError(document.querySelector('.nf-dialog'));
        return;
      }
    }
    const scope = this.scopeType();
    if (scope && this.levels().length && !f.levels.length) {
      this.formError.set(t('staff.userManagement.error.noLevel', 'Please choose at least one certification level.'));
      revealError(document.querySelector('.modal .acc-content'), '.alert-danger');
      return;
    }
    if (this.screensType() && !f.screens.some((x) => !x.endsWith(':hide-names'))) {
      this.formError.set(t('staff.userManagement.error.noScreen', 'Please tick at least one screen for the Dashboard Admin.'));
      revealError(document.querySelector('.modal .acc-content'), '.alert-danger');
      return;
    }
    const dfo = this.types().find((t) => t.roleId === f.roleId)?.hasDistricts;
    if (dfo && !f.states.length) {
      this.formError.set(t('staff.userManagement.error.noStates', "Please choose the MSME DFO's states."));
      revealError(document.querySelector('.modal .acc-content'), '.alert-danger');
      return;
    }
    if (dfo && !f.neftLists.length) {
      this.formError.set(t('staff.userManagement.error.noNeftList', 'Please tick Financial Assistance and / or Handholding.'));
      revealError(document.querySelector('.modal .acc-content'), '.alert-danger');
      return;
    }
    const { sectorActivity, levels, states, screens, districts, neftLists, tatDashboard, dashboardStates, misDashboard, misEdit, feedbackView, ratingsView, financialDashboard, financialTabs, ...details } = f;
    const dash = this.dashboardType();
    const type = this.types().find((x) => x.roleId === f.roleId);
    const body = {
      ...details,
      // 2026-11-24: the role, and the login type when it differs (the Incentives Master Admin).
      roleId: type?.role ?? f.roleId,
      ...(type?.typeId !== undefined && type.typeId !== type.role ? { typeId: type.typeId } : {}),
      stateCode: this.needsState() ? f.stateCode : null,
      // Master Admin / Ministry: the scope (Master Admin also its states).
      ...(scope ? { sectorActivity, levels, states: scope.hasStateScope ? states : [] } : {}),
      ...(this.screensType() ? { screens } : {}),
      ...(dfo ? { districts, neftLists } : {}),
      // 2026-12-03: the TAT dashboard tick and the dashboards' states (both sent: the API stores them together).
      ...(dash && (dash.hasTatDashboard || dash.hasDashboardStates) ? { tatDashboard: !!dash.hasTatDashboard && tatDashboard, dashboardStates: dash.hasDashboardStates ? dashboardStates : [] } : {}),
      // 2026-12-03 (approved MIS module): the MIS ticks, kept with the TAT dashboard's.
      ...(dash?.hasTatDashboard ? { misDashboard, misEdit: !dash.noMisEdit && misEdit } : {}),
      // 2026-12-09: the Feedback / Ratings view ticks, kept with them.
      // 2026-12-11: every Master Admin type (its module's feedback, ratings and Financial dashboard tab, on its own portal); the Ministry's / MSME DFO's tabs.
      ...(dash?.hasTatDashboard ? { feedbackView, ratingsView, financialDashboard } : {}),
      ...(dash?.hasFinancialTabs ? { financialTabs } : {}),
    };
    await this.run(
      () => (id ? this.http.put<MessageResponse>(`${this.api}/${encodeURIComponent(id)}`, body) : this.http.post<MessageResponse>(this.api, body)),
      !id,
    );
  }

  /** 2026-11-16 (the user): a block or an unblock asks for its reason (recorded and e-mailed to the login). */
  protected readonly reasonAsk = signal<ReasonAsk | null>(null);
  protected readonly reasonError = signal('');

  /**
   * 2026-11-17 (the user): Reset Password and the NEFT Admin's Block confirm in the shared pop-up (no more browser
   * confirm); the block asks for its reason (recorded and e-mailed). The other blocks and every unblock keep the reason pop-up.
   */
  protected readonly pending = signal<{ ask: ConfirmAsk; account: Account; action: 'reset-password' | 'block' } | null>(null);

  protected act(a: Account, action: 'block' | 'unblock' | 'reset-password'): void {
    this.reasonError.set('');
    const name = a.userName || a.userId;
    if (action === 'reset-password') {
      const to = plain(a.email);
      this.pending.set({ account: a, action, ask: {
        title: t('staff.userManagement.reset.title', 'Send a new password?'),
        message: to
          ? t('staff.userManagement.reset.messageTo', '{name} ({id}) gets a new password by e-mail at {email}. The current password stops working at once.', { name, id: a.userId, email: to })
          : t('staff.userManagement.reset.message', '{name} ({id}) gets a new password by e-mail. The current password stops working at once.', { name, id: a.userId }),
        confirmLabel: t('staff.userManagement.reset.confirmButton', 'Send new password'),
      } });
    } else if (action === 'block' && this.neft) {
      this.pending.set({ account: a, action, ask: {
        title: t('staff.neftAdmins.block.title', 'Block {name}?', { name }),
        message: t('staff.neftAdmins.block.message', 'The NEFT desk login cannot sign in until it is unblocked. Nothing is deleted; you can unblock it at any time.'),
        confirmLabel: t('staff.neftAdmins.block.confirmButton', 'Block login'),
        danger: true,
        duration: true,
        reason: { label: t('staff.neftAdmins.block.reasonLabel', 'Reason for blocking'), placeholder: t('staff.neftAdmins.block.reasonPlaceholder', "Shown in the login's history"),
          maxLength: 2000, hint: t('staff.neftAdmins.block.reasonHint', 'Kept in its history and e-mailed to the user.') },
      } });
    } else {
      this.reasonAsk.set({ action, userId: a.userId, userName: a.userName ?? null });
    }
  }

  protected async confirmed(p: { account: Account; action: 'reset-password' | 'block' }, reason: string, period?: BlockPeriodRequest): Promise<void> {
    if (p.action === 'block') {
      await this.blockOrUnblock({ action: 'block', userId: p.account.userId, userName: p.account.userName }, reason, period);
      return;
    }
    this.busy.set(true);
    this.error.set('');
    try {
      await firstValueFrom(this.http.post<MessageResponse>(`${this.api}/${encodeURIComponent(p.account.userId)}/reset-password`, null));
      this.pending.set(null);
      this.toast.success(t('staff.userManagement.toast.passwordSent', 'New password sent'), t('staff.userManagement.toast.sentTo', 'E-mailed to {to}',
        { to: plain(p.account.email) || t('staff.userManagement.toast.sentToFallback', 'the registered e-mail address') }));
      await this.load();
    } catch (err) {
      this.reasonError.set(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }

  protected async blockOrUnblock(r: ReasonAsk, reason: string, period?: BlockPeriodRequest): Promise<void> {
    this.busy.set(true);
    this.error.set('');
    try {
      const body = r.action === 'block' ? { reason, ...(period ?? {}) } : { reason };
      await firstValueFrom(this.http.post<MessageResponse>(`${this.api}/${encodeURIComponent(r.userId)}/${r.action}`, body));
      this.reasonAsk.set(null);
      this.pending.set(null);
      const block = r.action === 'block';
      const v = { name: r.userName || r.userId, id: r.userId };
      if (block) this.toast.success(t('staff.userManagement.toast.blocked', 'Login blocked'), t('staff.userManagement.toast.blockedText', '{name} ({id}) can no longer sign in. The reason was e-mailed.', v));
      else this.toast.success(t('staff.userManagement.toast.unblocked', 'Login unblocked'), t('staff.userManagement.toast.unblockedText', '{name} ({id}) can sign in again. The reason was e-mailed.', v));
      await this.load();
    } catch (err) {
      this.reasonError.set(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }

  private async run(call: () => Observable<MessageResponse>, added: boolean): Promise<void> {
    this.busy.set(true);
    this.error.set('');
    this.formError.set('');
    try {
      const r = await firstValueFrom(call());
      this.close();
      this.toast.success(added ? t('staff.userManagement.toast.added', 'Login added') : t('staff.userManagement.toast.updated', 'Login updated'), r.message);
      await this.load();
    } catch (err) {
      this.formError.set(apiErrorMessage(err));
      // 2026-11-21 (UI audit F2): the pop-up's error at the end of its body is scrolled into view.
      revealError(document.querySelector('.modal .acc-content'), '.alert-danger');
    } finally {
      this.busy.set(false);
    }
  }

  private async load(): Promise<void> {
    this.busy.set(true);
    try {
      const r = await firstValueFrom(this.http.get<AccountsResponse>(this.api));
      // 2026-11-24: the page tells the login types apart by `roleId`: the type's id (the Incentives Master Admin's is not its role).
      this.types.set(r.types.map((ty) => (ty.typeId !== undefined ? { ...ty, role: ty.roleId, roleId: ty.typeId } : ty)));
      this.states.set(r.states);
      this.accounts.set(r.accounts.map((a) => (a.typeId !== undefined ? { ...a, roleId: a.typeId } : a)));
      this.levels.set(r.levels ?? []);
      this.screenOptions.set(r.screens ?? []);
      this.blockEnds.set(r.blockEnds ?? {});
      this.loaded.set(true);
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }
}
