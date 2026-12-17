import { InjectionToken, computed, inject, signal } from '@angular/core';
import { CanActivateFn, Router, UrlTree } from '@angular/router';
import { AuthService, ClientConfigService, STAFF_NO_ACCESS_URL } from '@zed/shared';
import { menuScreenAllows } from '../staff-menu';
import { PORTAL_SYSTEM, PortalSystem } from '../../portal-system';
import { Row } from './assessment.api';
import { apiBasePath, withApiBase } from '../../api-base';
import { ReportKind, reportRoute } from '../../report/report.api';
import { onStates } from '../../msme/shared/states';
import { t } from '../../content/page-text';

/**
 * The system this build serves (PORTAL_SYSTEM), injectable so the assessment and monitoring pages can be tested
 * for each system. Consultancy and Surveillance differ in labels, columns and the actions their procedures support.
 */
export const ASSESSMENT_SYSTEM = new InjectionToken<PortalSystem>('ASSESSMENT_SYSTEM', { factory: () => PORTAL_SYSTEM });

/**
 * The report page of a record (2026-11-15: built from the live data, with Print and Download PDF), under this portal's base
 * (/Consultancy/, /surveillance/), for a new tab. An earlier milestone stored as a PDF opens from that page.
 */
export function reportPageHref(kind: ReportKind, zedId: string, certification: string, milestone?: number): string {
  return apiBasePath() + reportRoute({ kind, level: certification, zedId, milestone });
}

/** Milestone report page of a handholding unit. */
export function milestoneReportUrl(zedId: string, certification: string, milestone: number): string {
  return reportPageHref('milestone', zedId, certification, milestone);
}

/** State filter of the old list pages (LG state codes): the LG Directory masters (2026-11-08). */
export const STATES: (readonly [code: string, name: string])[] = [];
onStates((list) => STATES.splice(0, STATES.length, ...list.map((s) => [s.code, s.name] as const)));


/** Text of a column ('' when empty). */
export function text(row: Row | null | undefined, column: string): string {
  const v = row?.[column];
  return v === null || v === undefined ? '' : String(v);
}

/**
 * Component styles of the assessment details pages (desktop, site, remote, surveillance site review): the head line with
 * ZED ID / unit / level, the overview cards, photo grids, the section bars of the parameters, nested tables and the
 * submit bar under a tab. Shared here rather than in the V4 skin while only these pages use them.
 */
export const DETAILS_STYLES = `
  .head-ids { display: flex; flex-wrap: wrap; align-items: center; gap: 4px 10px; }
  .head-ids .zed-chip { margin: 0; }
  .overview { display: grid; grid-template-columns: minmax(0, 3fr) minmax(0, 2fr); gap: 18px; align-items: start; }
  @media (max-width: 991px) { .overview { grid-template-columns: minmax(0, 1fr); } }
  .kv > tbody > tr > th { width: 42%; background: var(--zt-tint-2); color: var(--zt-ink); font-weight: 600; }
  .card-head { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 8px; margin-bottom: 10px; }
  .card-head h4 { font-size: 16px; font-weight: 700; color: var(--zt-ink); margin: 0; }
  .coords { display: grid; grid-template-columns: max-content 1fr; gap: 6px 16px; margin: 0; }
  .coords dt { color: #5f6f70; font-weight: 600; }
  .coords dd { margin: 0; font-weight: 700; font-size: 16px; }
  .photo-grid { display: grid; grid-template-columns: repeat(auto-fill, minmax(170px, 1fr)); gap: 12px; align-items: start; }
  .photo-grid .evidence-img img { height: 170px; }
  .photo-verdict { display: flex; flex-direction: column; gap: 6px; align-items: flex-start; }
  .photo-row { display: flex; flex-wrap: wrap; gap: 8px; }
  .photo-row img { border-radius: 6px; }
  .photo-grid.tour .evidence-img img { height: 220px; }
  .photo-title { font-size: 14px; font-weight: 600; margin-bottom: 6px; }
  .req-results { border: 1px solid #cfe3e4; border-radius: 0 0 8px 8px; margin-bottom: 12px; }
  .req-results > .table { margin-bottom: 4px; }
  .photo-review { display: flex; flex-wrap: wrap; gap: 8px 24px; align-items: center; justify-content: space-between; margin: 4px 0 12px; }
  .section + .section { margin-top: 18px; }
  .panel-black { background: var(--zt-ink); border-radius: 8px; margin-bottom: 10px; }
  .panel-black .panel-body { font-weight: 600; padding: 10px 14px; }
  .exempt { font-size: 15px; margin: 4px 0 10px; }
  .section-title { font-size: 16px; font-weight: 700; color: var(--zt-ink); margin: 6px 0 10px; }
  .table.inner { margin: 0; border: 0; border-radius: 0; box-shadow: none; }
  td > input.btn, td > .btn, label > input.btn { margin: 4px 0 0 4px; }
  .radio-label { line-height: 30px; cursor: pointer; margin-right: 8px; }
  .final-remarks { margin-top: 12px; }
  /* 2026-12-15 (the user: "shift the position of the final submit button"): at the right edge, its note before it. */
  .submit-bar { display: flex; flex-wrap: wrap; justify-content: flex-end; align-items: center; gap: 8px 12px; margin-top: 18px; }
  .file-hint { display: flex; justify-content: space-between; color: #c13a45; font-size: small; margin-top: 4px; }
  .preview-img { max-width: 100%; }
`;

/** Long texts of a table folded to three lines (clamp-3) with a more / less link, by row key. */
export class Expanded {
  private readonly keys = signal<ReadonlySet<string>>(new Set());

  has(key: string): boolean {
    return this.keys().has(key);
  }

  toggle(key: string): void {
    this.keys.update((set) => {
      const next = new Set(set);
      if (!next.delete(key)) next.add(key);
      return next;
    });
  }
}

/** Truthy column (bit/1/'1'/true). */
export function flag(row: Row | null | undefined, column: string): boolean {
  const v = row?.[column];
  return v === true || v === 1 || v === '1' || v === 'true' || v === 'True';
}

export function num(row: Row | null | undefined, column: string): number {
  const n = Number(row?.[column]);
  return Number.isFinite(n) ? n : 0;
}

/** Address of a page of the current (old) portal, for screens not migrated yet. */
export function useLegacyPortal() {
  const base = signal('');
  inject(ClientConfigService).get().then((c) => base.set(c.legacyPortalUrl ?? '')).catch(() => undefined);
  return {
    base,
    // The staff MSME profile page of this portal; relative, so it stays under the build's base href.
    profile: (zedId: string) => `staff/msme-profile/${encodeURIComponent(zedId)}`,
    saDetails: (zedId: string, certification: string) =>
      base() ? `${base()}/Assessment/SaDetails?zedId=${encodeURIComponent(zedId)}&Certification=${encodeURIComponent(certification)}` : '',
    daDetails: (zedId: string, certification: string) =>
      base() ? `${base()}/Assessment/DaDetails?zedId=${encodeURIComponent(zedId)}&Certification=${encodeURIComponent(certification)}` : '',
    path: (path: string) => (base() ? base() + path : ''),
  };
}

/**
 * Child-route guard: the screen's roles (Users.RoleId) and sub-roles. 2026-11-21 (Assessor UI audit): with `menuRoute`, also the
 * conditions of that screen's menu entries on this portal (roles, sub-roles, kinds of agency: {@link menuScreenAllows}), so a typed
 * address opens only what the menu gives the login. A refused login gets the staff "no access" page naming the screen (as authGuard).
 */
export function staffScreenGuard(roles: number[], subRoles: string[] = [], anySubRole: string[] = [], menuRoute?: string): CanActivateFn {
  return async (_route, state) => {
    const auth = inject(AuthService);
    const router = inject(Router);
    await auth.ensureLoaded().catch(() => undefined);
    const user = auth.currentUser();
    if (!user) return router.parseUrl('/login');
    const subs = user.subRoles ?? [];
    const ok = roles.includes(user.roleId) && subRoles.every((s) => subs.includes(s)) && (!anySubRole.length || anySubRole.some((s) => subs.includes(s)))
      && (!menuRoute || menuScreenAllows(menuRoute, user.roleId, subs) !== false);
    return ok ? true : staffRefusal(router, state?.url);
  };
}

/**
 * Child-route guard of a screen that is a menu entry: only the logins its menu entries on this portal are for (2026-11-21, Assessor
 * UI audit: the scheme verification screens of the incentive agencies).
 */
export function staffMenuGuard(menuRoute: string): CanActivateFn {
  return async (_route, state) => {
    const auth = inject(AuthService);
    const router = inject(Router);
    await auth.ensureLoaded().catch(() => undefined);
    const user = auth.currentUser();
    if (!user) return router.parseUrl('/login');
    return menuScreenAllows(menuRoute, user.roleId, user.subRoles ?? []) !== false ? true : staffRefusal(router, state?.url);
  };
}

/** The staff "no access" page for a screen the login's role may not open (staff home when the address is not a staff screen). */
function staffRefusal(router: Router, url: string | undefined): UrlTree {
  const screen = (url ?? '').split(/[?#]/)[0];
  return screen.startsWith('/staff/') && screen !== STAFF_NO_ACCESS_URL
    ? router.createUrlTree([STAFF_NO_ACCESS_URL], { queryParams: { screen, reason: 'role' } })
    : router.parseUrl('/staff');
}

/**
 * A case's desktop, site and co-assessor, each with its role. 2026-12-04 (Master Admin audit): one person who is both the desktop
 * and the site assessor shows once ("Desktop & site") instead of twice with nothing to tell the lines apart (Monitoring, Completed).
 */
export function caseAssessors(row: Row): { name: string; id: string; role: string }[] {
  // 2026-12-05 (agency audit): a remote case's second assessor is the remote assessor (it read "Site" / "Desktop & site").
  const remote = text(row, 'ModeOfAssessment') === 'Remote Assessment';
  const desk = { name: text(row, 'DesktopAssessorName'), id: text(row, 'DesktopAssessorId'), role: t('staff.monitoring.assessorRole.desktop', 'Desktop') };
  const site = { name: text(row, 'SiteAssessorName'), id: text(row, 'SiteAssessorId'),
    role: remote ? t('staff.monitoring.assessorRole.remote', 'Remote') : t('staff.monitoring.assessorRole.site', 'Site') };
  const co = { name: text(row, 'CoAssessorName'), id: text(row, 'CoAssessorId'), role: t('staff.monitoring.assessorRole.co', 'Co-assessor') };
  const has = (p: { name: string; id: string }) => !!(p.name || p.id);
  if (has(desk) && has(site) && (desk.id || desk.name) === (site.id || site.name)) {
    return [{ ...desk, role: remote ? t('staff.monitoring.assessorRole.bothRemote', 'Desktop & remote')
      : t('staff.monitoring.assessorRole.both', 'Desktop & site') }, co].filter(has);
  }
  return [desk, site, co].filter(has);
}

/**
 * 2026-12-17 (certification e2e): where the MSME app took a photo (its Latitude / Longitude columns) as "26.44, 80.32"; '' when
 * not recorded (blank, not a number or 0).
 */
export function photoCoords(row: Row | null | undefined): string {
  const lat = text(row, 'Latitude').trim();
  const lng = text(row, 'Longitude').trim();
  const a = Number(lat);
  const b = Number(lng);
  return lat && lng && Number.isFinite(a) && Number.isFinite(b) && (a !== 0 || b !== 0) ? `${lat}, ${lng}` : '';
}
