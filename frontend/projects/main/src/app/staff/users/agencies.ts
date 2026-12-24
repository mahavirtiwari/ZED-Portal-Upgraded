import { Component, computed, inject, signal } from '@angular/core';
import { BlockPeriodRequest, SectorStop, blockDay, blockedLabel, blockedOnLabel, sectorStopLabel } from './block-duration';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { MessageResponse, apiErrorMessage } from '@zed/shared';
import { Observable, firstValueFrom } from 'rxjs';
import { ContentService, fillText } from '../../content/content-text';
import { TextPipe, t } from '../../content/page-text';
import { PageHead } from '../../msme/shared/page-head';
import { UsersTabs } from './users-tabs';
import { LinkageService } from '../linkage/linkage.api';
import { LABELS } from '../../portal-labels';
import { ChipFilter, FilterChip } from '../chip-filter';
import { ConfirmAsk, ConfirmDialog } from '../confirm-dialog';
import { ListCount, ListCounts } from '../list-counts';
import { PagedView, PagerComponent } from '../pager';
import { RowMenu, RowMenuItem } from '../row-menu';
import { staffCrumbs } from '../staff-crumbs';
import { STAFF_SYSTEM } from '../staff-menu';
import { ToastService } from '../toast';
import { PoCard } from '../expenditure/po-card';
import { LevelCount, LevelCounts } from './level-counts';
import { HistoryItem, UserHistoryPanel, blockHistoryItems } from './history-panel';
import { ReasonAsk, ReasonDialog } from './reason-dialog';
import { initialsOf, resetLinkAsk, sentTo } from './user-display';
import { AgencyLevel, AgencyRow, SECTOR_ACTIVITIES, SectorActivity, UsersApi, agencyLevels, rowValue } from './users.api';
import { PersonLink } from '../linkage/person-link';

/** 'levels': Agency level allocation (2026-11-08; before, the Bronze Assessment Agencies page). */
type Mode = 'all' | 'levels';
/** Which agencies the list shows: active / in-active (levels page: every level on / any level off). */
type StatusFilter = 'all' | 'on' | 'off';
/** Main: the sector type filter ('none' = not set yet). */
type SectorFilter = 'all' | SectorActivity | 'none';

/** A confirmation of the page: block, send a reset link, or turn a level on / off. */
interface Pending {
  kind: 'block' | 'reset' | 'level';
  agency: AgencyRow;
  ask: ConfirmAsk;
  level?: { code: AgencyLevel; name: string; allow: boolean };
}

const DISABLE_NOTE_KEY = 'staff.users.agencyLevel.disableNote';

/**
 * MasterAdmin list of assessment agencies. Port of Views/User/AssessmentAgencies.cshtml (block / unblock, edit) and
 * BronzeAssessmentAgencies.cshtml (enable / disable the levels); the route's `data.mode` ('all' | 'levels') picks the page.
 * 2026-11-17 (approved staff redesign, staff-01 / staff-03, pop-ups 01, 03, 04, 08, 09): counts that filter, chip filters,
 * a light table where each row has Edit and Assessors plus a ⋮ menu (reset link, history, block / unblock, each confirmed),
 * the SPOC mobile and e-mail (in full since 2026-11-18, the user: never masked), toasts for completed actions; the levels page has one
 * switch per level in its own column: on asks to confirm, off asks for the reason (e-mailed to the agency).
 * 2026-11-19 (the user: "All page wording"): every wording is the Admin's (Texts → Page wording, staff.agencies.*) or the
 * standard one written here and in agencies.html (t pipe, t()).
 */
@Component({
  selector: 'zed-staff-agencies',
  imports: [UsersTabs, PersonLink, FormsModule, RouterLink, PagerComponent, PageHead, ReasonDialog, ConfirmDialog, ListCounts, ChipFilter, RowMenu, UserHistoryPanel, PoCard, LevelCounts, TextPipe],
  templateUrl: './agencies.html',
  styles: `
    /* 2026-11-18 (the user: staff pages 'not aligned with SVG files'): staff-01 / staff-03 column widths (fixed layout, the
       agency column takes the rest), 320px search, the skin's buttons, avatars and pills (no page overrides). */
    .ag-bar { display: flex; flex-wrap: wrap; align-items: center; gap: 12px 24px; min-height: 62px; padding: 12px 16px; margin-bottom: 16px; }
    /* 2026-11-21 (UI audit L5): wide enough for "Search ID, name, SPOC, mobile or e-mail" (no longer shrunk by the chips). */
    .ag-search { position: relative; flex: 0 0 360px; max-width: 100%; }
    .ag-search svg { position: absolute; left: 12px; top: 50%; width: 16px; height: 16px; transform: translateY(-50%); fill: none; stroke: #6f8487; stroke-width: 2; }
    .ag-search input { padding-left: 36px; height: 38px; border-radius: 9px; background-image: none; }
    .ag-card { padding: 0; overflow: hidden; }
    /* 2026-11-27 (UI review: on a 1366px screen the 1250px table scrolled inside its 1114px card, and the agency column had
       94px): the columns share the card's width, so the table fits from 1000px and the agency name keeps about 200px. */
    .ag-table { min-width: 1000px; margin: 0; table-layout: fixed; }
    /* 2026-11-18: the Allocated column (level chips, two per line at most) beside the category. */
    .ag-table th.c-alloc { width: 13%; }
    .ag-table th.c-spoc { width: 15%; }
    .ag-table th.c-cat { width: 15%; }
    /* 2026-11-21 (UI audit L4): room for "ASSESSORS" on one line (headings no longer break inside a word). */
    .ag-table th.c-n { width: 116px; }
    .ag-table th.c-st { width: 96px; }
    .ag-table th.c-act { width: 220px; }
    .ag-table.is-levels th.c-cat { width: 280px; }
    .ag-table th.c-lv { width: 150px; }
    /* 2026-12-24 (audit): narrower windows left 120px for the agency, so its name and button ran over the next column. */
    @media (min-width: 768px) and (max-width: 1399.98px) { .ag-table:not(.is-levels):not(.is-cols) { min-width: 1120px; } .ag-table.is-levels { min-width: 860px; } .ag-table.is-levels th.c-cat { width: 190px; } .ag-table.is-levels th.c-lv { width: 104px; } }
    .ag-table td { vertical-align: middle; }
    /* 2026-12-15 (the user, Consultant Organisations): separator lines between the columns. */
    .ag-table.is-cols th + th, .ag-table.is-cols td + td { border-left: 1px solid #d9e4e5; }
    .ag-table.is-cols th + th { border-left-color: rgba(255, 255, 255, 0.28); }
    .ag-table tr.is-off .ag-name { color: #6f8487; }
    .ag { display: flex; gap: 10px; align-items: flex-start; min-width: 0; }
    .initials { flex: 0 0 34px; height: 34px; border-radius: 50%; background: var(--zt-tint); color: var(--zt-dark); display: grid; place-items: center; font-size: 11.5px; font-weight: 800; }
    tr.is-off .initials { background: #eef1f2; color: #6f8487; }
    .ag-text, .spoc { min-width: 0; display: flex; flex-direction: column; font-size: 11.5px; font-weight: 500; line-height: 16px; color: #6f8487; }
    .ag-text > *, .spoc > * { white-space: normal; overflow-wrap: break-word; }
    .ag-name, .spoc strong { font-size: 13.5px; font-weight: 700; line-height: 18px; color: var(--zt-ink); }
    .ag-id { font-weight: 600; }
    .chips { display: flex; flex-wrap: wrap; gap: 4px 6px; }
    .chips span { padding: 4px 11px; border-radius: 11px; background: var(--zt-tint); color: var(--zt-dark); font-size: 11px; font-weight: 700; letter-spacing: 0.4px; line-height: 14px; white-space: nowrap; }
    .chips .is-sector { background: #ecf0f0; color: #6f8487; }
    .chips .is-unset { background: #fdf2dc; color: #9a5f06; }
    .chips .is-wrap { white-space: normal; }
    .count { font-size: 16px; font-weight: 800; color: var(--zt-ink); }
    .sector-stop { display: inline-block; margin-top: 4px; }
    .acts { display: flex; flex-wrap: nowrap; gap: 8px; align-items: center; justify-content: flex-end; }
    .acts .btn { white-space: nowrap; }
    .lv-cell { text-align: center; }
    .sw { position: relative; width: 40px; height: 22px; border: 0; border-radius: 11px; background: #d5dcdd; padding: 0; transition: background .15s; }
    .sw::after { content: ''; position: absolute; top: 3px; left: 3px; width: 16px; height: 16px; border-radius: 50%; background: #fff; transition: left .15s; }
    .sw.on { background: #2f9e58; }
    .sw.on::after { left: 21px; }
    .sw:focus-visible { outline: 2px solid var(--zt-mid2, #2a8a8c); outline-offset: 2px; }
    .sw:disabled { opacity: .6; }
    .lv-state { display: block; font-size: 11.5px; font-weight: 500; color: #6f8487; margin-top: 2px; }
    .lv-why { display: block; max-width: 140px; margin: 2px auto 0; font-size: 11.5px; color: #9a5f06; overflow-wrap: anywhere; }
    .lv-why[data-off-on] { font-weight: 700; }
    .no-data .btn { margin-top: 8px; }
    .ag-nospoc { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 8px 16px; }
    .no-spoc { align-self: flex-start; padding: 2px 9px; border-radius: 10px; background: #fdf2dc; color: #9a5f06; font-size: 11.5px; font-weight: 700; }
    .loadingdiv { position: fixed; inset: 0; background: rgba(0,0,0,.35); display: flex; align-items: center; justify-content: center; z-index: 2000; }
    @media (max-width: 767.98px) {
      .ag-search { flex-basis: 100%; }
      .ag-table { min-width: 0; table-layout: auto; }
      .ag-table thead { display: none; }
      .ag-table, .ag-table tbody, .ag-table tr, .ag-table td { display: block; width: 100%; box-sizing: border-box; }
      .ag-table tr { border-bottom: 1px solid #e1eaea; padding: 8px 14px; }
      .ag-table td { border: 0 !important; padding: 5px 0; text-align: left !important; }
      .ag-table td[data-label]::before { content: attr(data-label); display: block; font-size: 11.5px; font-weight: 700; color: #5f6f70; text-transform: uppercase; }
      .ag-table td.half { display: inline-block; width: 50%; vertical-align: top; }
      .ag-text > *, .spoc > * { white-space: normal; }
      .acts { justify-content: flex-start; flex-wrap: wrap; }
      .lv-why { margin: 2px 0 0; }
    }
  `,
})
export class AgenciesPage {
  /** 2026-12-10: "Blocked until 17 Dec 2026" / "Blocked permanently". */
  protected readonly blockedLabel = blockedLabel;
  /** 2026-12-22 (the user: "not able to see the date of blocking"): "Blocked on 21 Dec 2026 · until 28 Dec 2026". */
  protected readonly blockedOnLabel = blockedOnLabel;
  /** 2026-12-21 (option B): "Services stopped until 17 Dec 2026" / "Services stopped". */
  protected readonly sectorStopLabel = sectorStopLabel;

  /** The sectors whose new cases are stopped for the agency. */
  protected sectorStops(a: AgencyRow): SectorStop[] {
    return a.SectorStops ?? [];
  }

  /** Is this login's own sector already stopped for the agency (its Block is then a Resume)? */
  private ownSectorStopped(a: AgencyRow): boolean {
    return !!a.StopSector && this.sectorStops(a).some((s) => s.sector === a.StopSector);
  }
  /** 2026-12-05: the Users tabs (lists ↔ Organisation tree) for a login that may use the linkage panel. */
  protected readonly canTree = inject(LinkageService).canUse();
  private readonly api = inject(UsersApi);
  private readonly toast = inject(ToastService);
  private readonly router = inject(Router);
  private readonly content = inject(ContentService);

  protected readonly mode: Mode = ['bronze', 'levels'].includes(inject(ActivatedRoute).snapshot.data['mode']) ? 'levels' : 'all';
  private readonly system = inject(STAFF_SYSTEM);
  protected readonly labels = LABELS[this.system];
  protected readonly title = computed(() =>
    this.mode === 'levels' ? t('staff.agencies.levels.title', 'Agency Level Allocation') : t('staff.agencies.title', '{agencies}', { agencies: this.labels.agencies }));
  protected readonly crumbs = computed(() => staffCrumbs({ label: this.title() }));
  protected readonly subtitle = computed(() =>
    this.mode === 'levels' ? t('staff.agencies.levels.subtitle', 'Choose which certification levels each agency can be allotted.') : null);
  /** Every level (Administration → Certification Levels, the Admin's too; 2026-11-08), and any the server's rows name. */
  protected readonly levels = computed(() => agencyLevels(this.agencies()));
  /** Consultancy's list has no Category column and calls the agency a Consultant Organisation. */
  protected readonly consultancy = this.system === 'consultancy';
  protected readonly word = computed(() => (this.consultancy ? t('staff.agencies.word.organisation', 'organisation') : t('staff.agencies.word.agency', 'agency')));
  /** The column and the row button of the agency's people (consultants on Consultancy). */
  protected readonly peopleColumn = computed(() =>
    this.consultancy ? t('staff.agencies.column.consultants', 'No. of Consultant') : t('staff.agencies.column.assessors', '{assessors}', { assessors: this.labels.assessors }));
  protected readonly peopleButton = computed(() =>
    this.consultancy ? t('staff.agencies.row.consultantsButton', 'Consultants') : t('staff.agencies.row.assessorsButton', '{assessors}', { assessors: this.labels.assessors }));
  /** 2026-11-18 (the user): units allocated per certification level, beside the category (main list only). */
  protected readonly showsAllocated = this.mode === 'all' && !this.consultancy;
  /** 2026-12-15 (the user): the Consultant Organisations list's cases allotted per milestone. */
  protected readonly showsMilestones = this.mode === 'all' && this.consultancy;

  /** The row's milestone counts named "Milestone 1"… (Admin → Texts); null when the server could not count them. */
  protected milestoneCounts(a: AgencyRow): LevelCount[] | null {
    return a.MilestoneCounts?.map((c) => ({ ...c, name: t('staff.agencies.milestone.name', 'Milestone {n}', { n: c.code }) })) ?? null;
  }
  /** 2026-11-18 (expenditure monitoring): the agency (organisation) whose purchase orders card is open. */
  protected readonly poFor = signal<AgencyRow | null>(null);

  protected readonly agencies = signal<AgencyRow[]>([]);
  protected readonly search = signal('');
  protected readonly status = signal<StatusFilter>('all');
  protected readonly sector = signal<SectorFilter>('all');
  protected readonly loading = signal(false);
  protected readonly error = signal('');
  protected readonly saving = signal(false);
  /** The open confirmation and the server's refusal shown in it. */
  protected readonly pending = signal<Pending | null>(null);
  protected readonly failed = signal('');
  /** 2026-11-16 (the user): an unblock asks for its reason (recorded and e-mailed to the user). */
  protected readonly reasonAsk = signal<ReasonAsk | null>(null);
  /** The history side panel (popup-08): the agency and its entries (null while loading). */
  protected readonly history = signal<{ agency: AgencyRow; items: HistoryItem[] | null; error: string } | null>(null);

  /** Of the whole list (not the filtered one). */
  protected readonly stats = computed(() => {
    const list = this.agencies();
    const on = list.filter((a) => this.active(a)).length;
    const assessors = list.reduce((n, a) => n + (a.NoOfUsers ?? 0), 0);
    return { total: list.length, on, off: list.length - on, assessors };
  });
  protected readonly counts = computed<ListCount[]>(() => {
    if (this.mode === 'levels') {
      return this.levels().map((l) => {
        const on = this.agencies().filter((a) => this.allowed(a, l.code)).length;
        return { key: 'level-' + l.code, label: t('staff.agencies.levels.count.enabled', '{level} enabled', { level: l.name }), value: on,
          sub: t('staff.agencies.levels.count.off', '{count} off', { count: this.agencies().length - on }) };
      });
    }
    const s = this.stats();
    return [
      { key: 'all', label: this.consultancy ? t('staff.agencies.count.organisations', 'Organisations') : t('staff.agencies.count.agencies', 'Agencies'), value: s.total },
      { key: 'on', label: t('staff.agencies.count.active', 'Active'), value: s.on, tone: 'good' },
      { key: 'off', label: t('staff.agencies.count.inactive', 'In-active'), value: s.off, tone: 'bad' },
      { key: 'assessors', label: t('staff.agencies.count.assessors', '{assessors}', { assessors: this.labels.assessors }), value: s.assessors },
    ];
  });
  protected readonly statusChips = computed<FilterChip[]>(() =>
    this.mode === 'levels'
      ? [{ key: 'all', label: t('staff.agencies.chip.all', 'All') }, { key: 'off', label: t('staff.agencies.levels.chip.anyOff', 'Any level off') },
          { key: 'on', label: t('staff.agencies.levels.chip.allOn', 'All levels on') }]
      : [{ key: 'all', label: t('staff.agencies.chip.all', 'All') }, { key: 'on', label: t('staff.agencies.chip.active', 'Active') },
          { key: 'off', label: t('staff.agencies.chip.inactive', 'In-active') }]);
  protected readonly sectorChips = computed<FilterChip[]>(() => {
    const counts: Record<SectorFilter, number> = { all: 0, Manufacturing: 0, Services: 0, Both: 0, none: 0 };
    for (const a of this.agencies()) {
      counts.all++;
      counts[a.SectorActivity ?? 'none']++;
    }
    // 2026-11-18 (the user: staff pages 'not aligned with SVG files'): the design has All / Manufacturing / Services / Both;
    // "Not set" only while some agency has no sector type (or it is the chosen filter).
    const none = counts.none || this.sector() === 'none' ? [{ key: 'none', label: t('staff.agencies.chip.sectorNotSet', 'Not set') }] : [];
    return [{ key: 'all', label: t('staff.agencies.chip.all', 'All') }, ...SECTOR_ACTIVITIES.map((a) => ({ key: a.value, label: a.label })), ...none]
      .map((c) => ({ ...c, count: counts[c.key as SectorFilter] }));
  });
  /**
   * 2026-12-17 (the user): the agencies without a SPOC name (registered before the forms required it; the unit's allotment mail
   * then names the agency itself). The list's notice counts them and its button shows only them.
   */
  protected readonly noSpocOnly = signal(false);
  protected readonly noSpocCount = computed(() => (this.mode === 'all' ? this.agencies().filter((a) => !this.hasSpoc(a)).length : 0));
  protected readonly filtering = computed(() => !!this.search().trim() || this.status() !== 'all' || this.sector() !== 'all' || this.noSpocOnly());

  protected readonly filtered = computed(() => {
    const s = this.search().trim().toLowerCase();
    const status = this.status();
    const sector = this.sector();
    return this.agencies().filter(
      (a) =>
        (status === 'all' || this.active(a) === (status === 'on')) &&
        (sector === 'all' || (a.SectorActivity ?? 'none') === sector) &&
        (!this.noSpocOnly() || !this.hasSpoc(a)) &&
        (!s || [a.UserId, a.UserName, a.SpocName, a.MobileNo, a.Email, a.Address, a.IdStatus].some((v) => (v ?? '').toLowerCase().includes(s))),
    );
  });
  /** Paged as the old list pages (10 per page, back to page 1 when the list changes). */
  protected readonly view = new PagedView(() => this.filtered());
  protected readonly initials = initialsOf;

  constructor() {
    // Message of the form page after creating an agency.
    const message = (globalThis.history?.state as { message?: unknown } | null)?.message;
    if (typeof message === 'string') this.toast.success(message);
    if (this.mode === 'levels') this.disableNote({ UserName: '' } as AgencyRow, ''); // starts loading the Admin's texts
    void this.load();
  }

  protected active(a: AgencyRow): boolean {
    return this.mode === 'levels' ? this.levels().every((l) => this.allowed(a, l.code)) : a.IsActive;
  }

  /** May this agency be allotted the level (not set = yes)? */
  protected allowed(a: AgencyRow, level: AgencyLevel): boolean {
    const field = this.levels().find((l) => l.code === level)?.field;
    return !field || rowValue(a, field) !== false;
  }

  protected reason(a: AgencyRow, level: AgencyLevel): string | null {
    const reasons = a.LevelReasons ?? {};
    return (rowValue(reasons, level) as string | null | undefined) || null;
  }

  /** 2026-12-22: the day a level that is off was turned off ("21 Dec 2026"), or null when not recorded. */
  protected offOn(a: AgencyRow, level: AgencyLevel): string | null {
    const on = rowValue(a.LevelOffOn ?? {}, level);
    return typeof on === 'string' && on ? blockDay(on) : null;
  }

  protected categories(a: AgencyRow): string[] {
    return [a.DesktopVerfi, a.SiteVerifi, a.FinanceVerfi].filter((c): c is string => !!c);
  }

  protected setStatus(key: string): void {
    this.status.set(key as StatusFilter);
  }

  protected setSector(key: string): void {
    this.sector.set(key as SectorFilter);
  }

  protected hasSpoc(a: AgencyRow): boolean {
    return !!a.SpocName?.trim();
  }

  /** A tile: the status tiles filter; Assessors opens their list. */
  protected pickCount(c: ListCount): void {
    if (c.key === 'assessors') void this.router.navigateByUrl('/staff/users/assessors');
    else this.status.set((c.key ?? 'all') as StatusFilter);
  }

  protected clearFilters(): void {
    this.search.set('');
    this.status.set('all');
    this.sector.set('all');
    this.noSpocOnly.set(false);
  }

  protected menu(a: AgencyRow): RowMenuItem[] {
    const word = this.word();
    // 2026-12-21 (the user: "Two edit button is not required"): Edit and the assessors' list are the row's own buttons, so the
    // menu no longer repeats them.
    const items: RowMenuItem[] = [];
    if (a.IsActive) items.push({ key: 'reset', label: t('staff.agencies.menu.reset', 'Send reset link'), icon: 'mail' });
    items.push({ key: 'history', label: t('staff.agencies.menu.history', 'View history'), icon: 'history' });
    items.push({ key: 'po', label: t('staff.agencies.menu.po', 'Purchase orders'), icon: 'file' });
    // 2026-12-21 (the user chose option B, then "Block only service cases"): a login limited to one sector only stops its sector's
    // new cases of any agency (StopSector); it cannot block the login. A login blocked before that can still be unblocked; a stopped
    // sector it covers is resumed from here.
    if (a.StopSector) {
      if (!a.IsActive) items.push({ key: 'unblock', label: t('staff.agencies.menu.unblock', 'Unblock {word}', { word }), icon: 'unlock' });
      else if (!this.ownSectorStopped(a))
        items.push({ key: 'block', label: t('staff.agencies.menu.stopSector', 'Stop {sector} cases', { sector: a.StopSector }), icon: 'lock', danger: true });
    } else {
      items.push(a.IsActive ? { key: 'block', label: t('staff.agencies.menu.block', 'Block {word}', { word }), icon: 'lock', danger: true }
        : { key: 'unblock', label: t('staff.agencies.menu.unblock', 'Unblock {word}', { word }), icon: 'unlock' });
    }
    for (const sector of a.ResumableSectors ?? [])
      items.push({ key: 'resume:' + sector, label: t('staff.agencies.menu.resumeSector', 'Resume {sector} cases', { sector }), icon: 'unlock' });
    return items;
  }

  protected picked(a: AgencyRow, key: string): void {
    switch (key) {
      case 'edit': void this.router.navigate(['/staff/users/agencies', a.UserId]); break;
      case 'assessors': void this.router.navigate(['/staff/users/assessors'], { queryParams: { agencyId: a.UserId } }); break;
      case 'reset': this.ask({ kind: 'reset', agency: a, ask: resetLinkAsk(a.UserName, a.UserId, a.Email, this.consultancy ? t('staff.agencies.reset.organisation', 'Consultant organisation') : t('staff.agencies.reset.agency', 'Assessment agency')) }); break;
      case 'history': void this.openHistory(a); break;
      case 'po': this.poFor.set(a); break;
      case 'block': this.ask({ kind: 'block', agency: a, ask: this.blockAsk(a) }); break;
      case 'unblock': this.reasonAsk.set({ action: 'unblock', userId: a.UserId, userName: a.UserName ?? null }); break;
      default:
        if (key.startsWith('resume:')) this.reasonAsk.set({ action: 'unblock', userId: a.UserId, userName: a.UserName ?? null, sector: key.slice(7) });
    }
  }

  /**
   * popup-03: what blocking does, in plain words, and a required reason.
   * 2026-11-18 (the user: staff pages 'not aligned with SVG files'): a lock tile, "ZEDAA0080 · 1 assessor" under the title,
   * the effects as red bullets. The design's "Tell the agency SPOC by e-mail" tick box is left out: the block API always
   * e-mails the agency (no choice to pass), so the pop-up says so instead.
   */
  private blockAsk(a: AgencyRow): ConfirmAsk {
    const name = a.UserName || a.UserId;
    const n = a.NoOfUsers ?? 0;
    const word = this.word();
    // One and many as two wordings (plural forms differ).
    const people = this.consultancy ? (n === 1 ? t('staff.agencies.block.consultant', 'consultant') : t('staff.agencies.block.consultants', 'consultants'))
      : (n === 1 ? this.labels.assessor : this.labels.assessors).toLowerCase();
    if (a.StopSector) {
      // 2026-12-21 (the user chose option B): a single-sector login stops only its sector's new cases of an agency serving both.
      const v = { name, sector: a.StopSector, word };
      return {
        title: t('staff.agencies.stop.title', 'Stop {sector} cases for {name}?', v),
        subtitle: t('staff.agencies.block.subtitle', '{id} · {count} {people}', { id: a.UserId, count: n, people }),
        icon: 'lock',
        points: [
          t('staff.agencies.stop.point1', 'No new {sector} case is allotted to {name}.', v),
          t('staff.agencies.stop.point2', '{name} still signs in and keeps every case already allotted to it, {sector} cases included, and its other sector.', v),
          t('staff.agencies.stop.point3', 'The reason is kept in its history and e-mailed to the {word} SPOC.', v),
        ],
        confirmLabel: t('staff.agencies.stop.confirmButton', 'Stop {sector} cases', v),
        danger: true,
        duration: true,
        reason: { label: t('staff.agencies.stop.reasonLabel', 'Reason for stopping'),
          placeholder: t('staff.agencies.block.reasonPlaceholder', "Shown in the {word}'s history", { word }), maxLength: 2000 },
      };
    }
    return {
      title: t('staff.agencies.block.title', 'Block {name}?', { name }),
      subtitle: t('staff.agencies.block.subtitle', '{id} · {count} {people}', { id: a.UserId, count: n, people }),
      icon: 'lock',
      points: [
        t('staff.agencies.block.point1', '{name} cannot sign in until it is unblocked.', { name }),
        t('staff.agencies.block.point2', 'Nothing is deleted. You can unblock the {word} at any time.', { word }),
        t('staff.agencies.block.point3', 'The reason is kept in its history and e-mailed to the {word} SPOC.', { word }),
      ],
      confirmLabel: t('staff.agencies.block.confirmButton', 'Block {word}', { word }),
      danger: true,
      // 2026-12-10: how long the block lasts.
      duration: true,
      reason: { label: t('staff.agencies.block.reasonLabel', 'Reason for blocking'),
        placeholder: t('staff.agencies.block.reasonPlaceholder', "Shown in the {word}'s history", { word }), maxLength: 2000 },
    };
  }

  /** A level switch (popup-09): turning it on confirms; turning it off asks for the reason, which is e-mailed to the agency. */
  protected toggleLevel(a: AgencyRow, level: { code: AgencyLevel; name: string }): void {
    const allow = !this.allowed(a, level.code);
    const n = level.name;
    // 2026-11-18 (the user: staff pages 'not aligned with SVG files'): popup-09: a warning tile, "Agency · ID" under the title,
    // amber bullets; the reason stays when a level is turned off (the user: "keep the reason when turning a level off"). The
    // level API always e-mails the agency, so the design's tick box is a line instead.
    const v = { level: n, name: a.UserName };
    const ask: ConfirmAsk = allow
      ? {
          title: t('staff.agencies.levels.on.title', 'Turn on {level} for this agency?', v),
          subtitle: `${a.UserName} · ${a.UserId}`,
          icon: 'check',
          points: [t('staff.agencies.levels.on.point1', '{name} can be allotted new {level} assessments again.', v),
            t('staff.agencies.levels.on.point2', 'The agency SPOC is told by e-mail.')],
          confirmLabel: t('staff.agencies.levels.on.confirmButton', 'Turn on {level}', v),
          cancelLabel: t('staff.agencies.levels.on.cancelButton', 'Keep {level} off', v),
        }
      : {
          title: t('staff.agencies.levels.off.title', 'Turn off {level} for this agency?', v),
          subtitle: `${a.UserName} · ${a.UserId}`,
          icon: 'warn',
          tone: 'warn',
          points: [this.disableNote(a, n), t('staff.agencies.levels.off.point2', 'You can turn {level} back on at any time.', v)].filter(Boolean),
          note: t('staff.agencies.levels.off.note', 'The reason is e-mailed to the agency SPOC.'),
          confirmLabel: t('staff.agencies.levels.off.confirmButton', 'Turn off {level}', v),
          cancelLabel: t('staff.agencies.levels.off.cancelButton', 'Keep {level} on', v),
          reason: { label: t('staff.agencies.levels.off.reasonLabel', 'Reason for turning it off'),
            placeholder: t('staff.agencies.levels.off.reasonPlaceholder', 'Why {level} assessments are turned off', v), maxLength: 2000 },
        };
    this.ask({ kind: 'level', agency: a, ask, level: { code: level.code, name: n, allow } });
  }

  /** The Admin's text (Admin → Texts, staff.users.agencyLevel.disableNote) as plain text; '' when the Admin hid it. */
  private disableNote(a: AgencyRow, level: string): string {
    const t = this.content.text(DISABLE_NOTE_KEY);
    if (t && !t.enabled) return '';
    if (t?.html) {
      const html = fillText(t.html, { Agency: a.UserName, Level: level });
      const plain = typeof DOMParser !== 'undefined' ? new DOMParser().parseFromString(html, 'text/html').body.textContent ?? '' : html.replace(/<[^>]*>/g, ' ');
      return plain.replace(/\s+/g, ' ').trim();
    }
    return `${a.UserName} won't be allotted new ${level} assessments. Work already allotted continues.`;
  }

  private ask(p: Pending): void {
    this.failed.set('');
    this.pending.set(p);
  }

  /** The confirmation's answer: the call, then a toast; a refusal stays in the pop-up. */
  protected async confirmed(reason: string, period?: BlockPeriodRequest): Promise<void> {
    const p = this.pending();
    if (!p) return;
    const id = p.agency.UserId;
    const call =
      p.kind === 'block' ? this.api.block('agencies', id, reason, period)
      : p.kind === 'reset' ? this.api.passwordReset('agencies', id)
      : this.api.levelAssessments(id, p.level!.code, p.level!.allow, p.level!.allow ? '' : reason);
    const message = await this.run(call, this.failed);
    if (message === null) return;
    this.pending.set(null);
    if (p.kind === 'reset')
      this.toast.success(t('staff.agencies.toast.resetSent', 'Reset link sent'), t('staff.agencies.toast.resetTo', 'E-mailed to {to}', { to: sentTo(message, p.agency.Email) }));
    else if (p.kind === 'block' && p.agency.StopSector)
      this.toast.success(t('staff.agencies.toast.sectorStopped', '{sector} cases stopped for {name}', { sector: p.agency.StopSector, name: p.agency.UserName }), message);
    else if (p.kind === 'block') this.toast.success(t('staff.agencies.toast.blocked', '{name} blocked', { name: p.agency.UserName }), message);
    else if (p.level!.allow) this.toast.success(t('staff.agencies.toast.levelOn', '{level} turned on', { level: p.level!.name }), message);
    else this.toast.success(t('staff.agencies.toast.levelOff', '{level} turned off', { level: p.level!.name }), message);
  }

  protected async unblockWithReason(r: ReasonAsk, reason: string): Promise<void> {
    const message = await this.run(this.api.unblock('agencies', r.userId, reason, r.sector), this.failed);
    if (message === null) return;
    this.reasonAsk.set(null);
    const name = r.userName || r.userId;
    if (r.sector) this.toast.success(t('staff.agencies.toast.sectorResumed', '{sector} cases resumed for {name}', { sector: r.sector, name }), message);
    else this.toast.success(t('staff.agencies.toast.unblocked', '{name} unblocked', { name }), message);
  }

  protected closeAsk(): void {
    if (this.saving()) return;
    this.pending.set(null);
    this.reasonAsk.set(null);
    this.failed.set('');
  }

  protected async openHistory(a: AgencyRow): Promise<void> {
    this.history.set({ agency: a, items: null, error: '' });
    try {
      const items = blockHistoryItems(await firstValueFrom(this.api.agencyHistory(a.UserId)), this.word());
      if (this.history()?.agency === a) this.history.set({ agency: a, items, error: '' });
    } catch (err) {
      if (this.history()?.agency === a) this.history.set({ agency: a, items: [], error: apiErrorMessage(err) });
    }
  }

  protected async load(): Promise<void> {
    this.loading.set(true);
    this.error.set('');
    try {
      this.agencies.set(await firstValueFrom(this.api.agencies()));
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.loading.set(false);
    }
  }

  /** The answer's message, or null after showing the refusal in `failed`. */
  private async run(call: Observable<MessageResponse>, failed: typeof this.failed): Promise<string | null> {
    this.saving.set(true);
    failed.set('');
    try {
      const r = await firstValueFrom(call);
      void this.load();
      return r.message;
    } catch (err) {
      failed.set(apiErrorMessage(err));
      return null;
    } finally {
      this.saving.set(false);
    }
  }
}
