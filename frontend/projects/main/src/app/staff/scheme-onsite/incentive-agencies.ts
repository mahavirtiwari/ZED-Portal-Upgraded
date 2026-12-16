import { Component, computed, inject, signal } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { TextPipe, t } from '../../content/page-text';
import { PageHead } from '../../msme/shared/page-head';
import { ConfirmAsk, ConfirmDialog, ConfirmResult } from '../confirm-dialog';
import { PagedView, PagerComponent, searchRows } from '../pager';
import { RowMenu, RowMenuItem } from '../row-menu';
import { staffCrumbs } from '../staff-crumbs';
import { ToastService } from '../toast';
import { AgencyAreaDrawer, areaSummary } from './agency-area-drawer';
import { IncentiveAgencyType, OnsiteAgencyRow, SchemeOnsiteApi } from './scheme-onsite.api';
import { blockedLabel } from '../users/block-duration';

type Action = 'edit' | 'deactivate' | 'activate' | 'reset';

/** The type's label (desktop / onsite verification). */
export function agencyTypeLabel(type: IncentiveAgencyType): string {
  return type === 'Desktop'
    ? t('staff.incentiveAgencies.type.desktop', 'Desktop verification')
    : t('staff.incentiveAgencies.type.onsite', 'Onsite verification');
}

/**
 * 2026-11-20 (the product owner): the Master Admin's "Incentive Verification Agencies" (it was "Onsite Verification Agencies") — the
 * agencies that verify incentive scheme applications, kept apart from the assessment agencies, each of one type: desktop verification
 * or onsite verification (desktop and onsite are always different agencies). Their type, states and districts, the schemes they serve,
 * their assessors; add, edit, activate / deactivate, send a set-password link.
 */
@Component({
  selector: 'zed-staff-incentive-agencies',
  imports: [RouterLink, PageHead, PagerComponent, RowMenu, ConfirmDialog, TextPipe, AgencyAreaDrawer],
  host: { class: 'list-v2 d-block' },
  template: `
    <zed-page-head [crumbs]="crumbs" [title]="'Incentive Verification Agencies' | t: 'staff.incentiveAgencies.title'"
                   [subtitle]="'Agencies that verify incentive scheme applications, at the desktop or onsite, by state and district. Desktop and onsite are always different agencies; assessment agencies are kept on their own page.' | t: 'staff.incentiveAgencies.sub'">
      <a routerLink="new" class="btn btn-primary" data-add>{{ '+ Add agency' | t: 'staff.incentiveAgencies.add' }}</a>
    </zed-page-head>
    <div class="zed-card oa-filters">
      <input type="search" class="form-control oa-q" maxlength="50" [placeholder]="'Search agencies' | t: 'staff.incentiveAgencies.search'"
             [attr.aria-label]="'Search agencies' | t: 'staff.incentiveAgencies.search'" [value]="search()" (input)="search.set($any($event.target).value)" />
      <select class="form-select oa-type" [attr.aria-label]="'Type of agency' | t: 'staff.incentiveAgencies.typeFilterAria'" [value]="type()" (change)="type.set($any($event.target).value)">
        <option value="">{{ 'All types' | t: 'staff.incentiveAgencies.typeAll' }}</option>
        <option value="Desktop">{{ 'Desktop verification' | t: 'staff.incentiveAgencies.type.desktop' }}</option>
        <option value="Onsite">{{ 'Onsite verification' | t: 'staff.incentiveAgencies.type.onsite' }}</option>
      </select>
    </div>
    @if (error()) { <div class="alert alert-danger" role="alert">{{ error() }}</div> }
    <div class="list-card">
      <div class="table-responsive">
        <table class="table table-zed">
          <thead>
            <tr>
              <th>{{ 'Agency' | t: 'staff.schemeOnsite.column.agency' }}</th>
              <th>{{ 'Type' | t: 'staff.incentiveAgencies.column.type' }}</th>
              <th>{{ 'SPOC' | t: 'staff.schemeOnsite.column.spoc' }}</th>
              <th>{{ 'States and districts' | t: 'staff.schemeOnsite.column.area' }}</th>
              <th>{{ 'Schemes' | t: 'staff.schemeOnsite.column.schemes' }}</th>
              <th class="text-end">{{ 'Verification Officers' | t: 'staff.schemeOnsite.column.assessors' }}</th>
              <th>{{ 'Status' | t: 'staff.schemeOnsite.column.status' }}</th>
              <th class="text-end">{{ 'Action' | t: 'staff.schemeOnsite.column.action' }}</th>
            </tr>
          </thead>
          <tbody>
            @for (r of view.page(); track r.userId) {
              <tr>
                <td class="unit-cell"><b>{{ r.userName }}</b><small>{{ r.userId }}</small></td>
                <td><span class="chip" [attr.data-type]="r.type">{{ typeLabel(r.type) }}</span></td>
                <td class="unit-cell"><b>{{ r.spocName || '–' }}</b><small>{{ r.email }}@if (r.mobileNo) { · {{ r.mobileNo }} }</small></td>
                <!-- 2026-11-26 (the user: every state on its own line "is not looking good"): a summary, its first states, and the
                     whole list in the side panel. -->
                <td class="oa-area">
                  @if (r.states.length) {
                    <button type="button" class="oa-area-btn" data-area (click)="areaOf.set(r)">{{ summary(r) }}</button>
                    <small class="oa-area-few">{{ firstStates(r) }}</small>
                  } @else { <span class="sub">–</span> }
                </td>
                <td>{{ schemeNames(r) || '–' }}</td>
                <td class="text-end">{{ r.assessors }}</td>
                <td><span [class]="'chip bd-chip ' + (r.isActive ? 'is-good' : 'is-bad')">{{ r.isActive ? ('Active' | t: 'staff.schemeOnsite.row.active') : blockedLabel(r.blockedUntil) }}</span></td>
                <td class="text-end">
                  <div class="oa-act">
                    <a class="btn btn-outline-primary btn-sm" [routerLink]="[r.userId]">{{ 'Edit' | t: 'staff.schemeOnsite.action.edit' }}</a>
                    <zed-row-menu [items]="menu(r)" [label]="'More actions for {name}' | t: 'staff.schemeOnsite.row.menuAria' : { name: r.userName }" (picked)="act(r, $event)" />
                  </div>
                </td>
              </tr>
            } @empty {
              @if (!loading()) {
                <tr><td colspan="8" style="padding: 0"><div class="no-data">{{ search() || type() ? ('No agency matches the search.' | t: 'staff.schemeOnsite.agencies.searchEmpty') : ('No incentive verification agency yet.' | t: 'staff.incentiveAgencies.empty') }}</div></td></tr>
              }
            }
          </tbody>
        </table>
      </div>
      <zed-pager [pager]="view" />
    </div>
    @if (dialog(); as d) {
      <zed-confirm-dialog [ask]="d.ask" [busy]="busy()" [failed]="failed()" inputId="oa-dialog-text" (decided)="confirm($event)" (cancel)="close()" />
    }
    @if (areaOf(); as a) { <zed-agency-area-drawer [agency]="a" [totalStates]="totalStates()" (closed)="areaOf.set(null)" /> }
    @if (loading()) { <div class="loadingdiv"><div class="loader"></div></div> }
  `,
  styles: `
    /* 2026-11-21 (UI audit L6): the search and the type side by side on one row (stacked on phones), as on the other lists. */
    .oa-filters { padding: 11px 15px; margin-bottom: 16px; display: flex; flex-wrap: nowrap; align-items: center; gap: 10px; }
    .oa-filters > .oa-q { flex: 0 1 320px; max-width: 320px; }
    .oa-filters > .oa-type { flex: 0 0 220px; width: 220px; max-width: 220px; }
    .oa-type { height: 38px; font-size: 13px; }
    .oa-q { height: 38px; border: 1.2px solid #b9cdcf; border-radius: 9px; font-size: 13px; }
    @media (max-width: 575.98px) {
      .oa-filters { flex-wrap: wrap; }
      .oa-filters > .oa-q, .oa-filters > .oa-type { flex: 1 1 100%; max-width: none; width: auto; }
    }
    .oa-area { min-width: 170px; }
    .oa-area-btn { border: 0; background: none; padding: 0; font: inherit; font-weight: 700; color: var(--zt-dark); text-align: left; text-decoration: underline; text-underline-offset: 3px; }
    .oa-area-few { display: block; margin-top: 2px; font-size: 11.5px; color: #5f6f70; }
    .oa-act { display: inline-flex; align-items: center; gap: 8px; white-space: nowrap; }
    .loadingdiv { position: fixed; inset: 0; background: rgba(0,0,0,.35); display: flex; align-items: center; justify-content: center; z-index: 2000; }
  `,
})
export class IncentiveAgenciesPage {
  protected readonly blockedLabel = blockedLabel;
  private readonly api = inject(SchemeOnsiteApi);
  private readonly toast = inject(ToastService);
  private readonly router = inject(Router);

  protected readonly crumbs = staffCrumbs({ label: t('staff.incentiveAgencies.title', 'Incentive Verification Agencies') });
  protected readonly rows = signal<OnsiteAgencyRow[]>([]);
  protected readonly search = signal('');
  /** '' = both types. */
  protected readonly type = signal<'' | IncentiveAgencyType>('');
  private readonly typed = computed(() => (this.type() ? this.rows().filter((r) => r.type === this.type()) : this.rows()));
  protected readonly view = new PagedView(() => searchRows(this.typed(), this.search()));
  protected readonly typeLabel = agencyTypeLabel;
  protected readonly loading = signal(false);
  protected readonly error = signal('');
  protected readonly dialog = signal<{ ask: ConfirmAsk; run: (r: ConfirmResult) => Promise<string> } | null>(null);
  protected readonly busy = signal(false);
  protected readonly failed = signal('');
  /** The agency whose states and districts the side panel shows. */
  protected readonly areaOf = signal<OnsiteAgencyRow | null>(null);
  /** The master list's states (for "All 36 states") and the schemes' names (the list sends codes). */
  protected readonly totalStates = signal(0);
  private readonly schemeName = signal<Record<string, string>>({});

  constructor() {
    void this.load();
    void this.loadOptions();
  }

  private async loadOptions(): Promise<void> {
    try {
      const o = await firstValueFrom(this.api.options());
      this.totalStates.set(o.states.length);
      this.schemeName.set(Object.fromEntries([...o.desktopSchemes, ...o.schemes].map((x) => [x.code, x.name])));
    } catch {
      // The codes and the plain state count stay shown.
    }
  }

  protected summary(r: OnsiteAgencyRow): string {
    return areaSummary(r, this.totalStates());
  }

  /** "UTTAR PRADESH (4), BIHAR, GOA +33 more": the first three states, a district count where not whole. */
  protected firstStates(r: OnsiteAgencyRow): string {
    if (this.totalStates() > 0 && r.states.length >= this.totalStates() && r.states.every((a) => !a.districts.length)) return '';
    const few = r.states.slice(0, 3).map((a) => (a.districts.length ? `${a.state} (${a.districts.length})` : a.state)).join(', ');
    const more = r.states.length - 3;
    return more > 0 ? t('staff.incentiveAgencies.area.more', '{few} +{n} more', { few, n: more }) : few;
  }

  protected schemeNames(r: OnsiteAgencyRow): string {
    const names = this.schemeName();
    return r.schemes.map((c) => names[c] ?? c).join(', ');
  }

  protected async load(): Promise<void> {
    this.loading.set(true);
    this.error.set('');
    try {
      this.rows.set(await firstValueFrom(this.api.list()));
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.loading.set(false);
    }
  }

  protected menu(r: OnsiteAgencyRow): (RowMenuItem & { key: Action })[] {
    return [
      { key: 'reset', label: t('staff.schemeOnsite.action.reset', 'Send set-password link'), icon: 'mail' },
      r.isActive
        ? { key: 'deactivate', label: t('staff.schemeOnsite.action.deactivate', 'Deactivate'), icon: 'lock', danger: true }
        : { key: 'activate', label: t('staff.schemeOnsite.action.activate', 'Activate'), icon: 'unlock' },
    ];
  }

  protected act(r: OnsiteAgencyRow, key: string): void {
    const subtitle = `${r.userName} · ${r.userId}`;
    this.failed.set('');
    switch (key as Action) {
      case 'edit':
        void this.router.navigate(['/staff/scheme-agencies', r.userId]);
        return;
      case 'reset':
        this.dialog.set({
          ask: {
            title: t('staff.schemeOnsite.dialog.resetTitle', 'Send a set-password link'), subtitle, icon: 'mail',
            message: t('staff.schemeOnsite.dialog.resetMessage', 'The agency’s SPOC gets an e-mail with a link to set a new password.'),
            confirmLabel: t('staff.schemeOnsite.dialog.resetButton', 'Send'),
          },
          run: async () => (await firstValueFrom(this.api.passwordReset(r.userId))).message,
        });
        return;
      case 'deactivate':
      case 'activate': {
        const active = key === 'activate';
        this.dialog.set({
          ask: {
            title: active ? t('staff.schemeOnsite.dialog.activateTitle', 'Activate the agency') : t('staff.schemeOnsite.dialog.deactivateTitle', 'Deactivate the agency'),
            subtitle, danger: !active, icon: active ? 'unlock' : 'lock', duration: !active,
            message: active
              ? t('staff.schemeOnsite.dialog.activateMessage', 'The agency can sign in again and is allotted applications of its states and districts.')
              : t('staff.schemeOnsite.dialog.deactivateMessage', 'The agency can no longer sign in and is not allotted new applications.'),
            reason: { label: t('staff.schemeOnsite.dialog.reasonLabel', 'Reason'), maxLength: 2000,
              hint: t('staff.schemeOnsite.dialog.reasonHint', 'Kept in the history and e-mailed to the agency.') },
            confirmLabel: active ? t('staff.schemeOnsite.dialog.activateButton', 'Activate') : t('staff.schemeOnsite.dialog.deactivateButton', 'Deactivate'),
          },
          run: async (res) => (await firstValueFrom(this.api.setActive(r.userId, active, res.reason, res.block))).message,
        });
        return;
      }
    }
  }

  protected close(): void {
    if (!this.busy()) this.dialog.set(null);
  }

  protected async confirm(r: ConfirmResult): Promise<void> {
    const d = this.dialog();
    if (!d || this.busy()) return;
    this.busy.set(true);
    try {
      const message = await d.run(r);
      this.dialog.set(null);
      this.toast.success(message);
      await this.load();
    } catch (err) {
      this.failed.set(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }
}
