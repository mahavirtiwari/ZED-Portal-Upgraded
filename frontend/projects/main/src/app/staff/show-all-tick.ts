import { HttpClient } from '@angular/common/http';
import { Component, Injectable, OnInit, computed, inject, input, output, signal } from '@angular/core';
import { AuthService } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { TextPipe, t } from '../content/page-text';
import { ShowAllState } from './show-all';
import { STAFF_SYSTEM, StaffRole } from './staff-menu';

export const DASHBOARD_REACH_API = '/api/staff/dashboard-reach';

/** GET api/staff/dashboard-reach: what "Show all" does for the login ('agencies', 'steps' or 'none') and whether the Admin allowed it. */
export interface DashboardReach { kind: 'agencies' | 'steps' | 'none'; canShowAll: boolean; ownAgencies: number; notLinked: number }

/** The reach of the signed-in login, read again on every dashboard opened (the Admin may have changed the tick). */
@Injectable({ providedIn: 'root' })
export class DashboardReachStore {
  private readonly http = inject(HttpClient);
  private readonly state = inject(ShowAllState);
  readonly reach = signal<DashboardReach | null>(null);

  async load(): Promise<void> {
    this.reach.set(null);
    try {
      const r = await firstValueFrom(this.http.get<DashboardReach>(DASHBOARD_REACH_API));
      this.reach.set(r);
      if (!r?.canShowAll && this.state.all()) this.state.set(false);   // the Admin took the tick back
    } catch {
      this.reach.set(null);   // no tick and no note: the figures themselves are not affected
    }
  }
}

/**
 * 2026-12-25 (the user: "Master admin, assessment agency can view only their Users dashboard only. There will be one button tick to see
 * the all" … "is it automatically allowed or through admin login"): the tick of the dashboards. Shown only to a login whose type the
 * Admin allowed (User Management → Dashboards); off at every sign-in, one tick for every dashboard (show-all.ts). The page reads its
 * figures again on (changed). The server checks the same permission.
 */
@Component({
  selector: 'zed-show-all-tick',
  imports: [TextPipe],
  template: `
    @if (reach(); as r) {
      @if (r.canShowAll && (r.kind === 'agencies' || (r.kind === 'steps' && steps()))) {
        <label class="sa" [class.on]="on()" data-show-all>
          <input type="checkbox" [checked]="on()" [disabled]="busy()" (change)="tick($any($event.target).checked)" />
          <span class="bx" aria-hidden="true"><svg viewBox="0 0 24 24"><path d="M5 12.5l4.5 4.5L19 7.5" /></svg></span>
          {{ r.kind === 'steps' ? ('Show all steps' | t: 'staff.showAll.stepsLabel')
            : orgWord() ? ('Show all organisations' | t: 'staff.showAll.orgsLabel') : ('Show all agencies' | t: 'staff.showAll.agenciesLabel') }}
        </label>
      }
    }
  `,
  styles: `
    .sa { position: relative; display: inline-flex; align-items: center; gap: 12px; margin: 0; min-height: 42px; padding: 8px 16px; border: 1px solid #b9d3d4;
      border-radius: 14px; background: #fff; color: var(--zt-ink); font-size: 14px; font-weight: 700; cursor: pointer; }
    .sa.on { background: var(--zt-tint); border-color: var(--zt-dark); }
    .sa input { position: absolute; inset: 0; width: 100%; height: 100%; margin: 0; opacity: 0; cursor: pointer; }
    .bx { flex: none; display: grid; place-items: center; width: 22px; height: 22px; border: 2px solid var(--zt-dark); border-radius: 7px; background: #fff; }
    .bx svg { width: 16px; height: 16px; fill: none; stroke: #fff; stroke-width: 3; stroke-linecap: round; stroke-linejoin: round; visibility: hidden; }
    .sa.on .bx { background: var(--zt-dark); } .sa.on svg { visibility: visible; }
    .sa:focus-within { outline: 3px solid color-mix(in srgb, var(--zt-mid) 55%, transparent); outline-offset: 2px; }
  `,
})
export class ShowAllTick implements OnInit {
  private readonly store = inject(DashboardReachStore);
  private readonly state = inject(ShowAllState);
  private readonly role = inject(AuthService).currentUser()?.roleId;
  protected readonly reach = this.store.reach;
  protected readonly on = this.state.all;
  readonly busy = input(false);
  /** Consultant organisations (Handholding) rather than agencies. */
  readonly orgWord = input(inject(STAFF_SYSTEM) === 'consultancy');
  /** The TAT dashboard: an agency's tick too ("Show all steps"). */
  readonly steps = input(false);
  readonly changed = output<boolean>();

  /** Only a Master Admin (and an agency, on the TAT dashboard) can have the tick. */
  ngOnInit(): void {
    if (this.role === StaffRole.MasterAdmin || (this.role === StaffRole.Agency && this.steps())) void this.store.load();
    else this.store.reach.set(null);
  }

  protected tick(on: boolean): void {
    this.state.set(on);
    this.changed.emit(on);
  }
}

/** The line under the title of a Master Admin's dashboard: whose agencies these are, and how many are not linked to the login. */
@Component({
  selector: 'zed-own-agencies-note',
  template: `@if (text(); as x) { <p class="oan" [class.none]="x.none" data-own-note>{{ x.text }}</p> }`,
  styles: `
    .oan { margin: 0 0 16px; padding: 10px 16px; border: 1px solid #cfe0e1; border-radius: 12px; background: #fff; font-size: 13px; color: #40585b; }
    .oan.none { background: #fdefd3; border-color: #f0dcae; color: #5f4304; }
  `,
})
export class OwnAgenciesNote {
  private readonly store = inject(DashboardReachStore);
  private readonly all = inject(ShowAllState).all;
  readonly orgWord = input(inject(STAFF_SYSTEM) === 'consultancy');

  protected readonly text = computed<{ text: string; none: boolean } | null>(() => {
    const r = this.store.reach();
    if (!r || r.kind !== 'agencies' || this.all()) return null;
    const org = this.orgWord();
    if (!r.ownAgencies) {
      const start = org ? t('staff.showAll.noneOrgsNote', 'No consultant organisation was created by your login, so this page shows none.')
        : t('staff.showAll.noneAgenciesNote', 'No agency was created by your login, so this page shows none.');
      return { none: true, text: start + ' ' + (r.canShowAll ? t('staff.showAll.tickNote', 'Tick "Show all" to see the others.')
        : t('staff.showAll.askNote', 'The Admin can allow you to see all of them.')) };
    }
    if (!r.notLinked) return null;
    if (r.notLinked === 1) return { none: false, text: org
      ? t('staff.showAll.notLinkedOrgNote', 'These are the consultant organisations you created. 1 other was created by another login.')
      : t('staff.showAll.notLinkedOneNote', 'These are the agencies you created. 1 other was created by another login.') };
    return { none: false, text: org
      ? t('staff.showAll.notLinkedOrgsNote', 'These are the consultant organisations you created. {count} others were created by another login.', { count: r.notLinked })
      : t('staff.showAll.notLinkedNote', 'These are the agencies you created. {count} others were created by another login.', { count: r.notLinked }) };
  });
}
