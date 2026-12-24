import { HttpClient, HttpParams } from '@angular/common/http';
import { DestroyRef, computed, effect, inject, signal } from '@angular/core';
import { AuthService, CurrentUser } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { t } from '../content/page-text';
import { StaffRole } from './staff-menu';
import { searchRows } from './pager';

/**
 * 2026-12-10 (the user: "Please provide search with email ID … only in master admin and operation admin logins and in dashboard logins
 * for all the modules … not in consultant organization, assessment agency, consultant, assessor logins"): the staff lists' search by
 * the unit's registered e-mail (Msme.PledgeEmailId / EmailId; backend Staff/Search/UnitEmailSearch.cs, which refuses the other logins).
 */

/** The searchBy value of the lists with a "Search by" choice (the API's UnitEmailSearch.SearchBy). */
export const EMAIL_SEARCH_BY = 'Email';

/** Shortest text looked up (UnitEmailSearch.MinLength). */
export const EMAIL_SEARCH_MIN = 3;

/**
 * The logins that have it: Admin, Master Admin (its operation admins and the Incentives Master Admin sign in with its role), the
 * Dashboard Admin (and the old Citizen Feedback / QC dashboard logins), Ministry and MSME DFO. Never agencies / consultant
 * organisations (2) or assessors / consultants / experts / verification officers (3).
 */
export const EMAIL_SEARCH_ROLES: readonly number[] = [
  StaffRole.Admin, StaffRole.StateCoordinator, StaffRole.MasterAdmin, StaffRole.Ministry, StaffRole.SuperAdmin, StaffRole.CitizenFeedback, StaffRole.QC,
];

export function canSearchByEmail(user: Pick<CurrentUser, 'roleId'> | null | undefined): boolean {
  return !!user && EMAIL_SEARCH_ROLES.includes(user.roleId);
}

/** The "Search by" choice. */
export function emailSearchOption(): string {
  return t('staff.emailSearch.option', 'E-mail ID');
}

/** The search box's example when "E-mail ID" is chosen. */
export function emailSearchHint(): string {
  return t('staff.emailSearch.placeholder', 'e.g. name@example.com');
}

/** A row's ZED ID (the lists name it ZedId or zedId). */
export function rowZedId(row: unknown): string {
  if (!row || typeof row !== 'object') return '';
  const r = row as Record<string, unknown>;
  const v = r['ZedId'] ?? r['zedId'] ?? r['ZEDID'] ?? r['ZedID'];
  return v === null || v === undefined ? '' : String(v).trim().toUpperCase();
}

/** A rejected copy's own ZED ID (ZEDM000123_D_45 → ZEDM000123), as the API's AssessmentInput.BaseZedId. */
export function baseZedId(id: string): string {
  const i = id.indexOf('_');
  return i > 0 ? id.slice(0, i) : id;
}

const NONE: ReadonlySet<string> = new Set<string>();

/**
 * The search box of a list filtered in the browser, for the logins that have the e-mail search: the units whose registered e-mail
 * contains the box's text (asked from the API a moment after typing stops), so a row of those units is found too. Other logins never
 * ask (and the API would refuse them). Create it in a field (it injects).
 */
export class UnitEmailMatch {
  private readonly http = inject(HttpClient);
  private readonly user = inject(AuthService).currentUser;
  /** Whether this login has the e-mail search. */
  readonly allowed = computed(() => canSearchByEmail(this.user()));
  /** The ZED IDs of the units whose e-mail contains the text (upper case). */
  readonly units = signal<ReadonlySet<string>>(NONE);
  private request = 0;

  constructor(query: () => string, delayMs = 300) {
    let timer: ReturnType<typeof setTimeout> | undefined;
    inject(DestroyRef).onDestroy(() => clearTimeout(timer));
    effect(() => {
      const q = query().trim();
      const ask = this.allowed() && q.length >= EMAIL_SEARCH_MIN && q.length <= 100;
      const request = ++this.request;
      clearTimeout(timer);
      if (!ask) {
        this.units.set(NONE);
        return;
      }
      timer = setTimeout(() => void this.lookUp(q, request), delayMs);
    });
  }

  private async lookUp(q: string, request: number): Promise<void> {
    try {
      const ids = await firstValueFrom(this.http.get<string[]>('/api/staff/unit-email-search', { params: new HttpParams().set('q', q) }));
      if (request === this.request) this.units.set(new Set(ids.map((id) => id.trim().toUpperCase())));
    } catch {
      if (request === this.request) this.units.set(NONE);
    }
  }

  /** The row is of a unit whose e-mail matches (a rejected copy by its own ZED ID too). */
  matches(row: unknown, zedId: (row: unknown) => string = rowZedId): boolean {
    const set = this.units();
    if (!set.size) return false;
    const id = zedId(row).trim().toUpperCase();
    return !!id && (set.has(id) || set.has(baseZedId(id)));
  }

  /** A ClientPager's search box finds these units' rows too. */
  attachTo<T extends object>(pager: { alsoMatch?: (row: T) => boolean }): this {
    pager.alsoMatch = (row: T) => this.matches(row);
    return this;
  }

  /** searchRows() plus the rows of the units whose e-mail matches, in the list's order. */
  search<T>(rows: readonly T[], query: string, zedId?: (row: unknown) => string): readonly T[] {
    const found = searchRows(rows, query);
    if (!query.trim() || !this.units().size || found.length === rows.length) return found;
    const hit = new Set(found);
    return rows.filter((r) => hit.has(r) || this.matches(r, zedId));
  }

  /** The search box's placeholder: the page's own, or for these logins the one that names the e-mail too. */
  placeholder(own: string, withEmail: string): string {
    return this.allowed() ? withEmail : own;
  }
}
