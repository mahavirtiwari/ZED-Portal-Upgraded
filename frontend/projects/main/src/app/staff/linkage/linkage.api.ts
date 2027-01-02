import { HttpClient } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { AuthService } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { PORTAL_SYSTEM } from '../../portal-system';
import { t } from '../../content/page-text';
import { isIncentivesAdmin, menuScreenAllows, StaffRole } from '../staff-menu';
import { blockedScreen } from '../sub-user-screens';
import { BlockHistoryEntry } from '../users/users.api';

/**
 * 2026-12-05 (the product owner: Master Admin and Operation Admin "have to search in new tabs for assessor/consultant etc, linkages
 * with their respective organisation"): the people / organisation linkage panel (api/staff/linkage, StaffLinkageController), on the
 * three staff portals. Clickable names (zed-person-link), "Find anyone" in the header and the Organisation tree open it.
 */
export interface LinkRef { id: string; name: string }

/** Desktop, Lead or Co: the person's part in a case. */
export interface CasePerson { id: string; name: string; part: 'Desktop' | 'Lead' | 'Co' | string }

export interface LinkCase {
  zedId: string;
  unitName: string | null;
  level: string;
  levelName: string;
  status: number;
  statusName: string;
  open: boolean;
  state: string | null;
  organisation: LinkRef | null;
  people: CasePerson[];
  assessmentDate: string | null;
  statusDate: string | null;
}

/**
 * An organisation's open cases in one status (code and name: main names a code by the case's flow, so a code may come twice).
 * 2026-12-22 (approved "Open cases by status" redesign): with its 5 newest cases (StaffLinkageController.StatusCasesShown).
 */
export interface LinkStatus { status: number; name: string; cases: number; latest?: LinkCase[] | null }

/** 2026-12-22: "Find a case" in an organisation's panel (api/staff/linkage/users/{id}/cases). */
export interface LinkCaseSearch { text: string; cases: LinkCase[]; tooShort: boolean }

export interface LinkMember { id: string; name: string; roleId: number; active: boolean; email: string | null; mobile: string | null; openCases: number }

export interface LinkUser {
  kind: 'organisation' | 'person';
  id: string;
  name: string;
  roleId: number;
  active: boolean;
  blockReason: string | null;
  email: string | null;
  mobile: string | null;
  pan: string | null;
  spoc: string | null;
  address: string | null;
  sectorActivity: string | null;
  createdOn: string | null;
  organisation: LinkRef | null;
  levels: { code: string; name: string; modes: string[] }[];
  states: string[];
  sectors: { code: string; name: string | null }[];
  cases: LinkCase[];
  openCases: number;
  byStatus: LinkStatus[];
  members: LinkMember[];
  purchaseOrders: { level: string; levelName: string; cases: number; used: number; inProgress: number; left: number; state: 'NoPo' | 'Open' | 'Low' | 'Stopped' | string }[];
  busy: { zedId: string | null; level: string; source: string; from: string; to: string }[];
  rating: { overall: number; month: string } | null;
  history: BlockHistoryEntry[];
  /** 2026-12-10 (agency panel redesign): an organisation's workload for the person allotting (null for a person). */
  workload?: LinkWorkload | null;
  /** 2026-12-10: the states cover the whole state master (one "All states (n)" chip). */
  allStates?: boolean;
}

/** Waiting, overdue and lapses: main and Surveillance only (the agency acceptance window); null elsewhere. */
export interface LinkWorkload { openCases: number; allottedThisMonth: number; waiting: number | null; overdue: number | null; lapses: number | null }

export interface LinkMsme {
  zedId: string;
  unitName: string | null;
  enterpriseName: string | null;
  ownerName: string | null;
  email: string | null;
  mobile: string | null;
  pan: string | null;
  state: string | null;
  district: string | null;
  cases: LinkCase[];
}

export interface LinkHit {
  type: 'organisation' | 'person' | 'msme';
  id: string;
  name: string;
  roleId: number;
  active: boolean;
  email: string | null;
  mobile: string | null;
  pan: string | null;
  organisation: LinkRef | null;
  state: string | null;
}

export interface LinkSearch { text: string; hits: LinkHit[]; tooShort: boolean }

export interface TreeMember { id: string; name: string; roleId: number; active: boolean; states: string[]; levels: string[]; openCases: number }

export interface TreeOrganisation {
  id: string; name: string; active: boolean; email: string | null; mobile: string | null; states: string[]; levels: string[]; openCases: number;
  members: TreeMember[];
}

export interface LinkTree { organisations: TreeOrganisation[]; unlinked: TreeMember[]; levels: string[]; states: string[] }

/** The shortest text the server searches (StaffLinkageController.MinSearch). */
export const MIN_SEARCH = 3;

@Injectable({ providedIn: 'root' })
export class LinkageApi {
  private readonly http = inject(HttpClient);

  search(q: string): Promise<LinkSearch> {
    return firstValueFrom(this.http.get<LinkSearch>('/api/staff/linkage/search', { params: { q } }));
  }

  user(id: string): Promise<LinkUser> {
    return firstValueFrom(this.http.get<LinkUser>(`/api/staff/linkage/users/${encodeURIComponent(id)}`));
  }

  /** 2026-12-22: an organisation's open cases whose ZED ID or unit name has the text (scoped as its panel; up to 10). */
  organisationCases(id: string, q: string): Promise<LinkCaseSearch> {
    return firstValueFrom(this.http.get<LinkCaseSearch>(`/api/staff/linkage/users/${encodeURIComponent(id)}/cases`, { params: { q } }));
  }

  msme(zedId: string): Promise<LinkMsme> {
    return firstValueFrom(this.http.get<LinkMsme>(`/api/staff/linkage/msme/${encodeURIComponent(zedId)}`));
  }

  tree(): Promise<LinkTree> {
    return firstValueFrom(this.http.get<LinkTree>('/api/staff/linkage/tree'));
  }
}

/** What the panel shows: a person or organisation (by login ID), a unit (ZED ID) or "Find anyone" (its text). */
export type LinkTarget = { kind: 'user'; id: string; name?: string } | { kind: 'msme'; id: string; name?: string } | { kind: 'search'; text: string };

/**
 * The signed-in login may use the panel: the Master Admin (not the Incentives Master Admin, whose screens are the incentive ones) and
 * an operation admin given the "Agencies and their assessors" screen (its users routes), as the server checks.
 */
export function canUseLinkage(user: { roleId: number; subRoles?: string[] | null; permissionRoutes?: string[] | null } | null | undefined): boolean {
  if (!user || user.roleId !== StaffRole.MasterAdmin || isIncentivesAdmin({ roleId: user.roleId, subRoles: user.subRoles ?? [] })) return false;
  return !user.permissionRoutes || user.permissionRoutes.some((r) => r.startsWith('/staff/users/agencies') || r.startsWith('/staff/users/surveillance-agencies'));
}

/**
 * The panel's state: a chain of what was opened in it (a name clicked inside replaces the content, Back returns), held for the
 * whole staff frame (LinkagePanel in staff-layout.ts draws it).
 */
@Injectable({ providedIn: 'root' })
export class LinkageService {
  private readonly auth = inject(AuthService);
  private readonly chain = signal<LinkTarget[]>([]);

  readonly canUse = computed(() => canUseLinkage(this.auth.currentUser()));
  readonly current = computed(() => this.chain().at(-1) ?? null);
  readonly canGoBack = computed(() => this.chain().length > 1);
  readonly depth = computed(() => this.chain().length);

  /** Opens the panel on a target (a new chain when the panel was closed; inside it, the next step). */
  open(target: LinkTarget): void {
    if (!this.canUse()) return;
    const now = this.current();
    if (now && same(now, target)) return;
    this.chain.update((c) => [...c, target]);
  }

  /** Starts a new chain (a name clicked on the page, the header's Find anyone). */
  start(target: LinkTarget): void {
    if (!this.canUse()) return;
    this.chain.set([target]);
  }

  /** The search text typed in the panel replaces its "Find anyone" step (not a new step per key). */
  setSearch(text: string): void {
    this.chain.update((c) => (c.at(-1)?.kind === 'search' ? [...c.slice(0, -1), { kind: 'search', text }] : [...c, { kind: 'search', text }]));
  }

  back(): void {
    this.chain.update((c) => c.slice(0, -1));
  }

  close(): void {
    this.chain.set([]);
  }
}

function same(a: LinkTarget, b: LinkTarget): boolean {
  return a.kind === b.kind && (a.kind === 'search' ? a.text === (b as { text: string }).text : a.id.toUpperCase() === (b as { id: string }).id.toUpperCase());
}

/** The review page of a case (as Monitoring opens it): the milestone page on Consultancy, else desktop / site details by status. */
export function caseLink(c: Pick<LinkCase, 'zedId' | 'level' | 'status'>): string {
  const zedId = encodeURIComponent(c.zedId);
  const level = encodeURIComponent(c.level);
  if (PORTAL_SYSTEM === 'consultancy') return `/staff/consultancy/milestones/${zedId}/${level}`;
  return `/staff/assessment/${c.status > 7 ? 'sa-details' : 'da-details'}/${zedId}/${level}`;
}

/** The full page of a login on the Users screens (none on Surveillance, whose lists have no page per login). */
export function userPageLink(kind: 'organisation' | 'person', id: string): string | null {
  if (PORTAL_SYSTEM === 'surveillance') return null;
  return kind === 'organisation' ? `/staff/users/agencies/${encodeURIComponent(id)}` : `/staff/users/assessors/${encodeURIComponent(id)}`;
}

/** The portal's word for a login's role (2 organisation, 3 person, 33 technical expert). */
export function roleWord(roleId: number): string {
  const consultancy = PORTAL_SYSTEM === 'consultancy';
  if (roleId === 2) return consultancy ? t('staff.linkage.role.consultantOrganisation', 'Consultant organisation') : t('staff.linkage.role.agency', 'Assessment agency');
  if (roleId === 33) return t('staff.linkage.role.technicalExpert', 'Technical expert');
  return consultancy ? t('staff.linkage.role.consultant', 'Consultant') : t('staff.linkage.role.assessor', 'Assessor');
}

/** A person's part in a case. */
export function partWord(part: string): string {
  const consultancy = PORTAL_SYSTEM === 'consultancy';
  switch (part) {
    case 'Desktop': return t('staff.linkage.part.desktop', 'Desktop assessor');
    case 'Lead': return consultancy ? t('staff.linkage.part.leadConsultant', 'Lead consultant') : t('staff.linkage.part.lead', 'Lead assessor');
    default: return consultancy ? t('staff.linkage.part.coConsultant', 'Co-consultant') : t('staff.linkage.part.co', 'Co-assessor');
  }
}

/** The level colour of a level chip (Bronze, Silver, Gold, ZED-X); '' for the other levels. */
export function levelTone(code: string, name = ''): string {
  const key = `${code} ${name}`.toLowerCase();
  if (key.includes('bronze')) return 'bronze';
  if (key.includes('silver')) return 'silver';
  if (key.includes('gold')) return 'gold';
  if (key.includes('zedx') || key.includes('zed-x')) return 'zedx';
  return '';
}

const SMALL_WORDS = new Set(['and', 'of', 'the']);

/** A state as written in the masters (often capitals) in normal case: "ANDAMAN AND NICOBAR ISLANDS" → "Andaman and Nicobar Islands". */
export function niceName(value: string): string {
  if (value !== value.toUpperCase()) return value;
  return value.toLowerCase().split(/(\s+)/)
    .map((w, i) => (i > 0 && SMALL_WORDS.has(w)) || !w.trim() ? w : w[0].toUpperCase() + w.slice(1)).join('');
}

// ---- 2026-12-22 (approved "Open cases by status" redesign): View all on Monitoring, and the status colours ----------------------

/** The Monitoring page ("View all N cases in the list"). */
export const MONITORING_ROUTE = '/staff/monitoring';

/**
 * The Monitoring stage (its ?status= tab: 2 not started, 3 in progress, 5 quality check, 4 non-conformance, 7 rejected) that lists
 * the cases of a case status (MonitoringInsights.StageOf); null when it depends on the case (9: by the mode and the remote
 * room) or no stage lists it: Monitoring then opens on the agency only.
 */
export function monitoringStage(status: number, system: string = PORTAL_SYSTEM): number | null {
  const stages: Record<number, number> = system === 'consultancy' ? { 8: 2, 13: 3, 15: 5 }
    : system === 'surveillance' ? { 1: 2, 8: 2, 2: 3, 3: 3, 13: 3, 4: 4, 14: 4, 5: 5, 15: 5, 7: 7, 17: 7 }
    : { 2: 2, 6: 2, 8: 2, 3: 3, 13: 3, 4: 4, 14: 4, 5: 5, 15: 5, 7: 7, 17: 7 };
  return stages[status] ?? null;
}

/** Monitoring's address for an organisation's status: ?agency= and, when one stage lists the status, ?status=. */
export function monitoringParams(agencyId: string, status: number, system: string = PORTAL_SYSTEM): Record<string, string | number> {
  const stage = monitoringStage(status, system);
  return stage === null ? { agency: agencyId } : { status: stage, agency: agencyId };
}

/** The signed-in login may open Monitoring (its route guard and, for an operation admin, the screens it was given). */
export function canOpenMonitoring(user: { roleId: number; subRoles?: string[] | null; permissionRoutes?: string[] | null } | null | undefined): boolean {
  if (!user || (user.roleId !== StaffRole.MasterAdmin && user.roleId !== StaffRole.Agency)) return false;
  const subs = user.subRoles ?? [];
  return menuScreenAllows(MONITORING_ROUTE, user.roleId, subs) !== false && blockedScreen(MONITORING_ROUTE, user.roleId, subs, user.permissionRoutes) === null;
}

/** A status colour: the bar and dot (solid), the count chip (tint background, ink text). */
export interface StatusColour { solid: string; tint: string; ink: string }

/** The fixed palette (the approved design's first six, then six more); the grey is for the statuses behind "+ N more". */
export const STATUS_PALETTE: readonly StatusColour[] = [
  { solid: '#4e8fd0', tint: '#e3eef8', ink: '#2563a8' },
  { solid: '#8a5cc2', tint: '#efe6f8', ink: '#6a3fa0' },
  { solid: '#2e9a6b', tint: '#e3f4e8', ink: '#1f7a3d' },
  { solid: '#e08a2e', tint: '#fdeedd', ink: '#a35a10' },
  { solid: '#c0392b', tint: '#fde4e1', ink: '#b03a2e' },
  { solid: '#2b8a9a', tint: '#def1f3', ink: '#1f6f7b' },
  { solid: '#c2577e', tint: '#fbe6ee', ink: '#9b3560' },
  { solid: '#7a8f2e', tint: '#eef3dc', ink: '#56661c' },
  { solid: '#4f5fbf', tint: '#e6e8f8', ink: '#3a479a' },
  { solid: '#b5892a', tint: '#f8efd9', ink: '#7d5c12' },
  { solid: '#a0522d', tint: '#f6e6dc', ink: '#7c3d1f' },
  { solid: '#5b7f9e', tint: '#e4ecf3', ink: '#3e5c76' },
];
export const REST_COLOUR: StatusColour = { solid: '#9aa7a8', tint: '#eceff0', ink: '#4c5a5b' };

/** A status's key (code and name). */
export const statusKey = (s: Pick<LinkStatus, 'status' | 'name'>): string => `${s.status}|${s.name}`;

/**
 * Each status's colour: the same status keeps its colour whatever the counts or the order (its palette place from its code and
 * name); two statuses of one panel that would share a place take the next free one, in the order of their codes.
 */
export function statusColours(list: readonly Pick<LinkStatus, 'status' | 'name'>[]): Map<string, StatusColour> {
  const taken = new Set<number>();
  const result = new Map<string, StatusColour>();
  const n = STATUS_PALETTE.length;
  for (const s of [...list].sort((a, b) => a.status - b.status || a.name.localeCompare(b.name))) {
    const key = statusKey(s);
    if (result.has(key)) continue;
    let place = [...key].reduce((h, ch) => (h * 31 + ch.charCodeAt(0)) >>> 0, 7) % n;
    for (let i = 0; i < n && taken.has(place); i++) place = (place + 1) % n;
    taken.add(place);
    result.set(key, STATUS_PALETTE[place]);
  }
  return result;
}
