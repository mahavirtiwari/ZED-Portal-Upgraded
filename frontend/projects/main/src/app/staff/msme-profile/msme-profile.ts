import { NgTemplateOutlet } from '@angular/common';
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { SamePanCount, SamePanUnits } from './same-pan';
import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { AuthService, MessageResponse, apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { EditHistoryTable } from '../../msme/edit-history/edit-history';
import { PORTAL_SYSTEM } from '../../portal-system';
import { dashboardSetting } from '../admin-portal';
import { PageHead } from '../../msme/shared/page-head';
import { DashIcon } from '../../msme/dashboard/dash-icon';
import { staffCrumbs } from '../staff-crumbs';
import { TextPipe, t } from '../../content/page-text';
import { cleanAddress } from '../address';
import { SideDrawer } from '../side-drawer';
import { NewTab } from '../new-tab';

export type ProfileRow = Record<string, string | number | boolean | null>;

export interface StaffMsmeProfile {
  unit: ProfileRow;
  enterprise: ProfileRow;
  certifications: string[];
}

/** Body of PUT api/staff/msme-profile/{zedId} (the SuperAdmin's EDIT PROFILE). */
export interface StaffMsmeProfileUpdate {
  ownerName: string;
  enterpriseName: string;
  emailId: string;
  pUnitName: string;
  twoDigitActivity: string;
  fourDigitActivity: string;
  fiveDigitActivity: string;
}

/** Link to the staff profile of a unit (replaces the legacy {portal}/Msme/Profile/{zedId} links). */
export function staffProfileLink(zedId: string): string {
  return `/staff/msme-profile/${encodeURIComponent(zedId)}`;
}

type EditField = keyof StaffMsmeProfileUpdate;

/** One label and value of a card (2026-12-12 redesign: label above value). */
export interface InfoRow {
  readonly label: string;
  source: 'unit' | 'enterprise';
  field: string;
  /** The whole row of the card (a long name). */
  wide?: boolean;
  /** Empty: "Not given" instead of a dash (the contact person given at registration). */
  notGiven?: boolean;
}

/** One field of the Super Admin's Edit profile side panel. */
export interface EditRow {
  readonly label: string;
  field: EditField;
  /** The NIC 2 digit: the sector drop-down. */
  select?: boolean;
  /** A long text (the NIC 4 and 5 digit activity): two lines, never cut off. */
  long?: boolean;
  maxLength: number;
}

/**
 * 2026-12-12 (the user, approved docs/design/msme-profile-2026-12-12.html): the facts of Views/Msme/Profile.cshtml in four cards:
 * Enterprise (with its key dates), Owner and contact person, Addresses, Selected unit activity (NIC). PAN, mobile and e-mail are in
 * the header's fact tiles, in full (2026-11-18, the user: never masked on signed-in pages).
 */
export const ENTERPRISE_ROWS: InfoRow[] = [
  { get label() { return t('staff.msmeProfile.field.enterpriseName', 'Enterprise name'); }, source: 'enterprise', field: 'EnterpriseName', wide: true },
  { get label() { return t('staff.msmeProfile.field.organisationTypeName', 'Organisation type'); }, source: 'enterprise', field: 'OrganisationTypeName' },
  { get label() { return t('staff.msmeProfile.field.enterpriseTypee', 'Enterprise type'); }, source: 'enterprise', field: 'EnterpriseTypee' },
  { get label() { return t('staff.msmeProfile.field.majorActivityName', 'Major activity'); }, source: 'enterprise', field: 'MajorActivityName' },
  { get label() { return t('staff.msmeProfile.field.totalEmp', 'Total employees'); }, source: 'enterprise', field: 'TotalEmp' },
  { get label() { return t('staff.msmeProfile.field.dicName', 'DIC name'); }, source: 'enterprise', field: 'DicName', wide: true },
];

export const OWNER_ROWS: InfoRow[] = [
  { get label() { return t('staff.msmeProfile.field.ownerName', 'Owner name'); }, source: 'enterprise', field: 'OwnerName', wide: true },
  { get label() { return t('staff.msmeProfile.field.gender', 'Gender'); }, source: 'enterprise', field: 'Gender' },
  { get label() { return t('staff.msmeProfile.field.socialCategoryName', 'Social category'); }, source: 'enterprise', field: 'SocialCategoryName' },
  { get label() { return t('staff.msmeProfile.field.pH', 'Physically handicapped'); }, source: 'enterprise', field: 'PH' },
];

/** 2026-12-03 (the product owner): the contact person the unit gave at registration (dbo.Msme, migration 0131), on all three portals. */
export const CONTACT_ROWS: InfoRow[] = [
  { get label() { return t('staff.msmeProfile.contact.name', 'Name'); }, source: 'unit', field: 'ContactPersonName', notGiven: true },
  { get label() { return t('staff.msmeProfile.field.contactPersonDesignation', 'Designation'); }, source: 'unit', field: 'ContactPersonDesignation', notGiven: true },
  { get label() { return t('staff.msmeProfile.field.contactPersonMobile', 'Mobile number'); }, source: 'unit', field: 'ContactPersonMobile', notGiven: true },
  { get label() { return t('staff.msmeProfile.field.contactPersonEmail', 'E-mail ID'); }, source: 'unit', field: 'ContactPersonEmail', notGiven: true },
];

export const EDIT_ROWS: { readonly title: string; rows: EditRow[] }[] = [
  {
    get title() { return t('staff.msmeProfile.edit.enterpriseTitle', 'Enterprise'); },
    rows: [
      { get label() { return t('staff.msmeProfile.field.ownerName', 'Owner name'); }, field: 'ownerName', maxLength: 200 },
      { get label() { return t('staff.msmeProfile.field.enterpriseName', 'Enterprise name'); }, field: 'enterpriseName', maxLength: 250 },
      { get label() { return t('staff.msmeProfile.field.emailId', 'Registered e-mail'); }, field: 'emailId', maxLength: 250 },
    ],
  },
  {
    get title() { return t('staff.msmeProfile.edit.unitTitle', 'Selected unit'); },
    rows: [
      { get label() { return t('staff.msmeProfile.field.pUnitName', 'Unit name'); }, field: 'pUnitName', maxLength: 250 },
      { get label() { return t('staff.msmeProfile.field.twoDigitActivity', 'NIC 2 digit'); }, field: 'twoDigitActivity', select: true, maxLength: 250 },
      { get label() { return t('staff.msmeProfile.field.fourDigitActivity', 'NIC 4 digit'); }, field: 'fourDigitActivity', long: true, maxLength: 250 },
      { get label() { return t('staff.msmeProfile.field.fiveDigitActivity', 'NIC 5 digit'); }, field: 'fiveDigitActivity', long: true, maxLength: 250 },
    ],
  },
];

const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];

/** A stored date ("09/10/2002", "2002-10-09", "2002-10-09T00:00:00") as "9 Oct 2002" with its sort key; the text as it is otherwise. */
export function profileDate(value: string): { text: string; key: number } {
  const v = value.trim();
  let m = /^(\d{1,2})[/.-](\d{1,2})[/.-](\d{4})/.exec(v);
  let d: [number, number, number] | null = m ? [+m[3], +m[2], +m[1]] : null;
  if (!d && (m = /^(\d{4})-(\d{1,2})-(\d{1,2})/.exec(v))) d = [+m[1], +m[2], +m[3]];
  if (!d || d[1] < 1 || d[1] > 12 || d[2] < 1 || d[2] > 31) return { text: v, key: Number.MAX_SAFE_INTEGER };
  return { text: `${d[2]} ${MONTHS[d[1] - 1]} ${d[0]}`, key: d[0] * 10000 + d[1] * 100 + d[2] };
}

/**
 * An address as stored without Udyam's labels ("Flat No:- AMLOH ROAD, City:- MANDI GOBINDGARH" → "AMLOH ROAD, MANDI GOBINDGARH"), its
 * empty parts and the parts shown on their own as tags (district, state, PIN).
 */
export function plainAddress(value: unknown, ...shownApart: string[]): string {
  const apart = shownApart.map((x) => x.trim().toLowerCase()).filter(Boolean);
  return cleanAddress(value)
    .split(', ')
    .map((p) => p.replace(/^[^:,]{1,60}:\s*[-–]?\s*/, '').trim())
    .filter((p) => p && !apart.includes(p.toLowerCase()))
    .join(', ');
}

/** "24-Manufacture of basic metals" as its code and its words. */
export function nicParts(value: string): { code: string; text: string } {
  const m = /^\s*(\d{1,6})\s*[-–:]\s*(.*)$/.exec(value);
  return m ? { code: m[1], text: m[2].trim() } : { code: '', text: value.trim() };
}

/**
 * Staff "View Profile" of a unit (all three portals). Port of Views/Msme/Profile.cshtml (Basic Information, Selected Unit,
 * Selected Unit Activity), read through api/staff/msme-profile/{zedId}, which checks the role and, for agencies and
 * assessors, the allotment. On the main portal the SuperAdmin can EDIT PROFILE (names, e-mail, unit name, NIC codes),
 * as on the old page.
 * 2026-11-17 (the user's staff design 15): an identity header (the unit, its Udyam number, ZED ID, type and levels) with the
 * links to its ZED ID history and assessment details, the facts in four cards on a two-column grid, PAN / e-mail / mobile
 * in full (2026-11-18, the user: no masking, no Show / Hide).
 * 2026-11-18 (the user: staff pages 'not aligned with SVG files', staff-15): equal-height card pairs with the design's fields (the
 * others in a full-width card below), the NIC activity as one line, Back with its icon, the edit history as a table with paging.
 * 2026-12-12 (the user, approved docs/design/msme-profile-2026-12-12.html): the header names the selected unit (PUnitName, the plant
 * chosen at registration) with the enterprise under it, a level medal, and fact tiles (PAN, State · District, mobile, e-mail, units of
 * the same PAN); the facts in four cards (Enterprise with its key dates, Owner and contact person, Addresses side by side without
 * Udyam's "Label:-" parts, the NIC as steps); the Super Admin's Edit profile in the right side panel. Styles: styles/_msme-profile.scss.
 */
@Component({
  selector: 'zed-staff-msme-profile',
  imports: [FormsModule, NgTemplateOutlet, RouterLink, EditHistoryTable, SamePanUnits, SamePanCount, SideDrawer, PageHead, DashIcon, TextPipe],
  templateUrl: './msme-profile.html',
})
export class StaffMsmeProfilePage {
  private readonly http = inject(HttpClient);
  private readonly roleId = inject(AuthService).currentUser()?.roleId ?? 0;
  /** A sub-user's (and a limited dashboard login's) screens; null = every screen of its role. */
  private readonly permissionRoutes = inject(AuthService).currentUser()?.permissionRoutes ?? null;

  private mayOpen(route: string): boolean {
    return !this.permissionRoutes || this.permissionRoutes.some((r) => r === route || route.startsWith(r + '/'));
  }
  private readonly route = inject(ActivatedRoute);
  /**
   * 2026-12-13 (code review): the unit of the address, followed when it changes (the header's ZED ID search and the linkage panel
   * open another unit in this same page, which Angular reuses): the page then loads that unit, not the one opened first.
   */
  private readonly id = signal(this.route.snapshot.paramMap.get('zedId') ?? '');
  protected get zedId(): string {
    return this.id();
  }
  protected readonly enterpriseRows = ENTERPRISE_ROWS;
  protected readonly ownerRows = OWNER_ROWS;
  protected readonly contactRows = CONTACT_ROWS;
  protected readonly editRows = EDIT_ROWS;
  protected readonly crumbs = computed(() => staffCrumbs({ label: t('staff.msmeProfile.crumb', 'MSME Profile') }));
  /** ZED ID history: the logins with that screen (Master Admin and the dashboard logins). */
  /** 2026-11-22 (Consultancy Operation Admin audit: the button opened a "no access" page): a sub-user only when it was given it. */
  protected readonly historyLink = [7, 10, 11, 17].includes(this.roleId) && this.mayOpen('/staff/history') ? ['/staff/history'] : null;
  /** Assessment details of each level (not on the consultancy portal: handholding has no assessment pages; 2026-12-14 the
   * user: not for an agency login). */
  protected readonly assessmentLinks = computed(() => {
    if (PORTAL_SYSTEM === 'consultancy' || ![7, 3, 10, 8, 11, 17].includes(this.roleId)) return [];
    const levels = this.profile()?.certifications ?? [];
    return levels.map((c) => ({ level: c, link: ['/staff/assessment/da-details', this.zedId, c], label: levels.length > 1 ? t('staff.msmeProfile.assessmentLevelLink', 'Assessment details · {level}', { level: c }) : t('staff.msmeProfile.assessmentLink', 'Assessment details') }));
  });
  protected readonly profile = signal<StaffMsmeProfile | null>(null);
  protected readonly loading = signal(true);
  protected readonly error = signal('');
  protected readonly success = signal('');
  /** The applicant's change history: MasterAdmin, SuperAdmin, Ministry, CitizenFeedback and QC (as the API allows). */
  protected readonly seesEditHistory = [7, 10, 8, 11, 17].includes(this.roleId);
  protected get editHistoryUrl(): string {
    return `/api/staff/msme-edit-history/${encodeURIComponent(this.zedId)}`;
  }

  /** EDIT PROFILE: SuperAdmin only, and only the main portal's procedure updates the unit. */
  protected readonly canEdit = this.roleId === 10 && PORTAL_SYSTEM === 'main' && dashboardSetting(inject(AuthService).currentUser(), 'main', 'edits');
  protected readonly editing = signal(false);
  protected readonly saving = signal(false);
  protected form: StaffMsmeProfileUpdate = emptyForm();
  private readonly sectors = signal<string[]>([]);
  /** The NIC 2 digit drop-down: the sector master, plus the unit's present value if it is not in it. */
  protected readonly sectorOptions = computed(() => {
    const current = this.text(this.profile()?.unit ?? {}, 'TwoDigitActivity');
    const list = this.sectors();
    return current && !list.includes(current) ? [current, ...list] : list;
  });

  /** The registered office and the plant: the street part without Udyam's labels, then district, state and PIN as tags. */
  protected readonly addresses = computed(() => {
    const p = this.profile();
    if (!p) return [];
    const one = (row: ProfileRow, line: string, district: string, state: string, pin: string, plant: boolean) => {
      const tags = [this.text(row, district), this.text(row, state)].map((x) => x.trim()).filter(Boolean);
      const code = this.text(row, pin).trim();
      return { plant, line: plainAddress(row[line], ...tags, code) || '-', tags, pin: code };
    };
    return [
      one(p.enterprise, 'Address', 'DistrictName', 'StateName', 'Pincode', false),
      one(p.unit, 'PAddress', 'PDistrictName', 'PStateName', 'PPin', true),
    ];
  });

  /** Key dates in order: incorporated, applied for ZED, production commenced (the ones given). */
  protected readonly keyDates = computed(() => {
    const p = this.profile();
    if (!p) return [];
    const commenced = this.text(p.unit, 'WhetherProdCommenced').trim();
    return [
      { label: t('staff.msmeProfile.date.incorporated', 'Incorporated'), value: this.text(p.unit, 'IncorporationDate'), field: 'IncorporationDate', note: '' },
      { label: t('staff.msmeProfile.date.applied', 'Applied for ZED'), value: this.text(p.enterprise, 'AppliedDate'), field: 'AppliedDate', note: '' },
      { label: t('staff.msmeProfile.date.commenced', 'Production commenced'), value: this.text(p.enterprise, 'CommmenceDate'), field: 'CommmenceDate',
        note: /^no$/i.test(commenced) ? t('staff.msmeProfile.date.notCommenced', 'Not yet') : '' },
    ]
      .filter((d) => d.value.trim() || d.note)
      .map((d) => ({ ...d, ...profileDate(d.value) }))
      .sort((a, b) => a.key - b.key);
  });

  /** The NIC steps: the major activity, then the 2, 4 and 5 digit codes. */
  protected readonly nicSteps = computed(() => {
    const u = this.profile()?.unit ?? {};
    return [
      { label: t('staff.msmeProfile.nic.majorActivity', 'Major activity'), field: 'Activity', code: '', text: this.text(u, 'Activity').trim() },
      { label: t('staff.msmeProfile.field.twoDigitActivity', 'NIC 2 digit'), field: 'TwoDigitActivity', ...nicParts(this.text(u, 'TwoDigitActivity')) },
      { label: t('staff.msmeProfile.field.fourDigitActivity', 'NIC 4 digit'), field: 'FourDigitActivity', ...nicParts(this.text(u, 'FourDigitActivity')) },
      { label: t('staff.msmeProfile.field.fiveDigitActivity', 'NIC 5 digit'), field: 'FiveDigitActivity', ...nicParts(this.text(u, 'FiveDigitActivity')) },
    ];
  });

  /** The level of the header's medal: the highest the unit is in (its colour), none for a unit without one. */
  protected readonly medal = computed(() => {
    const levels = (this.profile()?.certifications ?? []).map((c) => c.toLowerCase().replace(/[^a-z]/g, ''));
    return ['zedx', 'gold', 'silver', 'bronze'].find((l) => levels.includes(l)) ?? 'none';
  });

  constructor() {
    this.route.paramMap.pipe(takeUntilDestroyed()).subscribe((params) => {
      const next = params.get('zedId') ?? '';
      if (this.loads > 0 && next === this.id()) return;
      this.id.set(next);
      this.profile.set(null);
      this.error.set('');
      this.success.set('');
      this.editing.set(false);
      this.loading.set(true);
      void this.load();
    });
  }

  /** Each load's number: only the latest one's answer is shown (an older unit's late answer is dropped). */
  private loads = 0;

  private async load(): Promise<void> {
    const mine = ++this.loads;
    try {
      const profile = await firstValueFrom(this.http.get<StaffMsmeProfile>(this.url));
      if (mine === this.loads) this.profile.set(profile);
    } catch (err) {
      if (mine !== this.loads) return;
      // 2026-11-21 (UI audit W6): a 404 (the API's bare "Not Found") says which ZED ID was not found.
      this.error.set(err instanceof HttpErrorResponse && err.status === 404
        ? t('staff.msmeProfile.notFoundIdError', 'No unit with ZED ID {zedId} was found, or it is not allotted to you.', { zedId: this.zedId })
        : apiErrorMessage(err) === 'Unexpected error occurred. Please try after some time.'
          ? t('staff.msmeProfile.notFoundError', 'This unit was not found or is not allotted to you.') : apiErrorMessage(err));
    } finally {
      if (mine === this.loads) this.loading.set(false);
    }
  }

  /** The Refresh button: the profile read again. */
  protected refresh(): void {
    this.loading.set(true);
    this.error.set('');
    void this.load();
  }

  private get url(): string {
    return `/api/staff/msme-profile/${encodeURIComponent(this.zedId)}`;
  }

  protected async startEdit(): Promise<void> {
    const p = this.profile();
    if (!p) return;
    this.success.set('');
    this.error.set('');
    this.form = {
      ownerName: this.text(p.enterprise, 'OwnerName'), enterpriseName: this.text(p.enterprise, 'EnterpriseName'),
      emailId: this.text(p.enterprise, 'EmailId'), pUnitName: this.text(p.unit, 'PUnitName'),
      twoDigitActivity: this.text(p.unit, 'TwoDigitActivity'), fourDigitActivity: this.text(p.unit, 'FourDigitActivity'),
      fiveDigitActivity: this.text(p.unit, 'FiveDigitActivity'),
    };
    this.editing.set(true);
    if (!this.sectors().length) {
      try {
        this.sectors.set(await firstValueFrom(this.http.get<string[]>('/api/staff/msme-profile/sectors')));
      } catch (err) {
        this.error.set(apiErrorMessage(err));
      }
    }
  }

  protected cancelEdit(): void {
    this.error.set('');
    this.editing.set(false);
  }

  protected async update(): Promise<void> {
    this.error.set('');
    this.saving.set(true);
    try {
      const r = await firstValueFrom(this.http.put<MessageResponse>(this.url, this.form));
      this.editing.set(false);
      await this.load();
      this.success.set(r.message || t('staff.msmeProfile.toast.saved', 'Success'));
    } catch (err) {
      // 2026-12-12: shown in the Edit profile panel.
      this.error.set(apiErrorMessage(err));
    } finally {
      this.saving.set(false);
    }
  }

  protected text(row: ProfileRow, field: string): string {
    const v = row[field];
    return v === null || v === undefined ? '' : String(v);
  }

  protected show(row: ProfileRow, field: string): string {
    return this.text(row, field) || '-';
  }

  /** A card field's value; empty: a dash, or "Not given" for the contact person. */
  protected value(p: StaffMsmeProfile, r: InfoRow): string {
    const v = this.text(r.source === 'unit' ? p.unit : p.enterprise, r.field).trim();
    return v || (r.notGiven ? t('staff.msmeProfile.notGiven', 'Not given') : '-');
  }

  /** "PUNJAB · FATEHGARH SAHIB" (the enterprise's state and district). */
  protected stateDistrict(p: StaffMsmeProfile): string {
    return [this.text(p.enterprise, 'StateName'), this.text(p.enterprise, 'DistrictName')].map((x) => x.trim()).filter(Boolean).join(' · ') || '-';
  }

  /**
   * 2026-12-12 (the user: the unit name selected at registration on every screen): the header names the selected unit (PUnitName);
   * the enterprise only when the unit has no name.
   */
  protected name(p: StaffMsmeProfile): string {
    return this.text(p.unit, 'PUnitName').trim() || this.text(p.enterprise, 'EnterpriseName').trim() || this.zedId;
  }

  private readonly newTab = inject(NewTab);
  protected back(): void {
    this.newTab.back();
  }
}

function emptyForm(): StaffMsmeProfileUpdate {
  return { ownerName: '', enterpriseName: '', emailId: '', pUnitName: '', twoDigitActivity: '', fourDigitActivity: '', fiveDigitActivity: '' };
}
