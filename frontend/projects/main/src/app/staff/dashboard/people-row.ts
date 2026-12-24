import { Component, Injectable, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { AuthService } from '@zed/shared';
import { Observable, firstValueFrom } from 'rxjs';
import { STAFF_SYSTEM, menuFor } from '../staff-menu';
import { UsersApi } from '../users/users.api';
import { t } from '../../content/page-text';

export type PeopleKey = 'agencies' | 'assessors';

/** A list's count: every account and the active ones; null while loading, 'error' when it could not be read. */
export type PeopleCount = { total: number; active: number } | null | 'error';

/** The list page of each count (the same route on the main and the Consultancy portal). */
export const PEOPLE_ROUTES: Record<PeopleKey, string> = { agencies: '/staff/users/agencies', assessors: '/staff/users/assessors' };

/**
 * 2026-12-11 (the user: the "number of assessment agency and assessors are not visible" on the certification Master Admin's
 * dashboard): the counts of the Assessment Agencies and Assessors lists (Consultancy: Consultant Organisations and Consultants),
 * read from the lists themselves (api/staff/users/agencies and /assessors) so the numbers are the ones those pages show, an
 * operation admin's scope included. Kept for the session; the dashboard's Refresh reads them again.
 */
@Injectable({ providedIn: 'root' })
export class PeopleCounts {
  private readonly api = inject(UsersApi);
  readonly agencies = signal<PeopleCount>(null);
  readonly assessors = signal<PeopleCount>(null);
  private readonly read = new Set<PeopleKey>();

  /** Reads the counts of these lists unless they were read before (fresh: again). */
  load(keys: readonly PeopleKey[], fresh = false): void {
    for (const key of keys) {
      if (this.read.has(key) && !fresh) continue;
      this.read.add(key);
      void this.count(key);
    }
  }

  private async count(key: PeopleKey): Promise<void> {
    const target = key === 'agencies' ? this.agencies : this.assessors;
    try {
      const list: Observable<{ IsActive?: boolean | null }[]> = key === 'agencies' ? this.api.agencies() : this.api.allAssessors('', '');
      const rows = await firstValueFrom(list);
      target.set({ total: rows.length, active: rows.filter((r) => r.IsActive === true).length });
    } catch {
      target.set('error');
      this.read.delete(key);
    }
  }
}

/**
 * The dashboard's people tiles, above "Needs your attention": a tile per list the login may open (its menu has the page: the
 * Master Admin, an operation admin given the screen), each a link to it with the total and the active accounts. The certification
 * and Consultancy portals only; nothing for other logins.
 */
@Component({
  selector: 'zed-people-row',
  imports: [RouterLink],
  template: `
    @if (tiles().length) {
      <section class="pr" data-export="headline" aria-labelledby="pr-h">
        <h2 class="pr-h" id="pr-h">{{ heading() }}</h2>
        <div class="pr-grid">
          @for (p of tiles(); track p.key) {
            <a class="pr-item" [routerLink]="p.route" [attr.data-key]="p.key" [attr.aria-label]="p.aria">
              <span class="pr-icon" aria-hidden="true"><svg viewBox="0 0 24 24"><path [attr.d]="p.icon" /></svg></span>
              <span class="pr-text"><b>{{ p.value }}</b><span>{{ p.label }}@if (p.sub) {&ngsp;<small [class.is-error]="p.failed">· {{ p.sub }}</small>}</span></span>
              <svg class="pr-go no-export" viewBox="0 0 24 24" aria-hidden="true"><path d="M9 6l6 6-6 6" /></svg>
            </a>
          }
        </div>
      </section>
    }
  `,
  styles: `
    .pr { margin-bottom: 20px; }
    .pr-h { font-size: 11px; font-weight: 800; letter-spacing: 1px; text-transform: uppercase; color: #6f8487; margin: 0 0 10px; }
    .pr-grid { display: grid; grid-template-columns: repeat(4, minmax(0, 1fr)); gap: 16px; }
    .pr-item { display: flex; align-items: center; gap: 14px; min-height: 72px; padding: 10px 16px; background: #fff; border: 1px solid #dde7e8; border-radius: 14px;
      box-shadow: 0 3px 10px rgba(16, 61, 64, .06); color: var(--zt-ink); text-decoration: none; }
    .pr-item:hover { border-color: #b9cdcf; background: var(--zt-pale); }
    .pr-item:focus-visible { outline: 2px solid var(--zt-dark); outline-offset: 2px; }
    .pr-icon { flex: none; display: grid; place-items: center; width: 40px; height: 40px; border-radius: 10px; background: var(--zt-tint); color: var(--zt-dark); }
    svg { width: 20px; height: 20px; fill: none; stroke: currentColor; stroke-width: 2; stroke-linecap: round; stroke-linejoin: round; }
    .pr-text { flex: 1; min-width: 0; display: flex; flex-direction: column; }
    .pr-text b { font-size: 20px; font-weight: 800; line-height: 22px; color: var(--zt-dark); font-variant-numeric: tabular-nums; }
    .pr-text span { font-size: 12.5px; font-weight: 500; line-height: 17px; color: #3d5559; white-space: normal; overflow-wrap: break-word; }
    .pr-text small { font-size: 12px; font-weight: 600; color: #1e7a3c; white-space: nowrap; }
    .pr-text small.is-error { color: #c8473c; white-space: normal; }
    .pr-go { flex: none; width: 16px; height: 16px; color: #6f8487; }
    @media (max-width: 991.98px) { .pr-grid { grid-template-columns: repeat(2, minmax(0, 1fr)); } }
    @media (max-width: 575.98px) { .pr-grid { grid-template-columns: 1fr; } }
  `,
})
export class PeopleRow {
  private readonly counts = inject(PeopleCounts);
  private readonly user = inject(AuthService).currentUser;
  private readonly system = inject(STAFF_SYSTEM);
  private readonly consultancy = this.system === 'consultancy';

  /** The lists this login's menu opens (main and Consultancy only). */
  private readonly keys = computed<PeopleKey[]>(() => {
    const u = this.user();
    if (!u || (this.system !== 'main' && !this.consultancy)) return [];
    const menu = menuFor(u.roleId, u.subRoles ?? [], this.system, u.permissionRoutes);
    return (['agencies', 'assessors'] as const).filter((k) => menu.some((i) => i.route === PEOPLE_ROUTES[k]));
  });

  protected readonly heading = computed(() =>
    this.consultancy
      ? t('staff.dashboard.people.consultancy.heading', 'Consultant organisations and consultants')
      : t('staff.dashboard.people.heading', 'Assessment agencies and assessors'),
  );

  protected readonly tiles = computed(() =>
    this.keys().map((key) => {
      const c = key === 'agencies' ? this.counts.agencies() : this.counts.assessors();
      const label = this.label(key);
      const ok = c !== null && c !== 'error';
      const value = ok ? c.total.toLocaleString('en-IN') : c === 'error' ? '–' : '…';
      const sub = ok ? t('staff.dashboard.people.active', '{count} active', { count: c.active.toLocaleString('en-IN') })
        : c === 'error' ? t('staff.dashboard.people.error', 'could not be counted') : '';
      return {
        key, label, value, sub, failed: c === 'error', route: PEOPLE_ROUTES[key], icon: key === 'agencies' ? ICON_ORGANISATION : ICON_PEOPLE,
        aria: ok ? t('staff.dashboard.people.itemAria', '{total} {label}, {active} active', { total: value, label, active: c.active.toLocaleString('en-IN') }) : label,
      };
    }),
  );

  constructor() {
    this.counts.load(this.keys());
  }

  /** Refresh on the dashboard: the counts again. */
  refresh(): void {
    this.counts.load(this.keys(), true);
  }

  /** The tiles as rows of the dashboard export's headline sheet: the label, the total and (in the third column) the active ones. */
  sheetRows(): (string | number | null)[][] {
    return this.keys().flatMap((key) => {
      const c = key === 'agencies' ? this.counts.agencies() : this.counts.assessors();
      return c && c !== 'error' ? [[this.label(key), c.total, null], [t('staff.dashboard.people.activeSheet', '{label} (active)', { label: this.label(key) }), c.active, null]] : [];
    });
  }

  private label(key: PeopleKey): string {
    if (key === 'agencies') {
      return this.consultancy ? t('staff.dashboard.people.consultancy.agencies', 'Consultant organisations') : t('staff.dashboard.people.agencies', 'Assessment agencies');
    }
    return this.consultancy ? t('staff.dashboard.people.consultancy.assessors', 'Consultants') : t('staff.dashboard.people.assessors', 'Assessors');
  }
}

/** A building (an organisation) and two people, as stroke paths on a 24 grid. */
const ICON_ORGANISATION = 'M3 21h18M5 21V7l7-4 7 4v14M9 9h.01M15 9h.01M9 13h.01M15 13h.01M10 21v-4h4v4';
const ICON_PEOPLE = 'M16 19v-1a4 4 0 0 0-4-4H7a4 4 0 0 0-4 4v1M9.5 10a3.5 3.5 0 1 0 0-7 3.5 3.5 0 0 0 0 7M21 19v-1a4 4 0 0 0-3-3.87M16 3.13a3.5 3.5 0 0 1 0 6.75';
