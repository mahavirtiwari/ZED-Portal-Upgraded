import { HttpClient } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { AuthService } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { PORTAL_SYSTEM } from '../../portal-system';
import { t } from '../../content/page-text';
import { isIncentivesAdmin, StaffRole } from '../staff-menu';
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
  byStatus: { status: number; name: string; cases: number }[];
  members: LinkMember[];
  purchaseOrders: { level: string; levelName: string; cases: number; used: number; inProgress: number; left: number; state: 'NoPo' | 'Open' | 'Low' | 'Stopped' | string }[];
  busy: { zedId: string; level: string; source: string; from: string; to: string }[];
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
