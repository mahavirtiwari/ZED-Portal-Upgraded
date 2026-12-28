import { PersonLink } from '../linkage/person-link';
import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router } from '@angular/router';
import { AuthService, apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { ASSESSMENT_SYSTEM, caseAssessors } from '../assessment/assessment-shared';
import { MonitoringApi, MonitoringCounts, Row, StageCount } from './monitoring.api';
import { ChipFilter, FilterChip } from '../chip-filter';
import { TableExport } from '../table-export';
import {
  PENDING, STEP_ORDER, dateLabel, delayChips, delayClass, stepChips, stepLabels, tatDaysLeft, trackOf, trackTabs,
} from './monitoring-tat';
import { PagedView, PagerComponent } from '../pager';
import { UnitEmailMatch } from '../unit-email-search';
import { HANDHOLDING_LEVEL_CODES, levelCodes, levelName } from '../../msme/shared/levels';
import { PageHead } from '../../msme/shared/page-head';
import { OwnAgenciesNote, ShowAllTick } from '../show-all-tick';
import { ListCount, ListCounts } from '../list-counts';
import { staffCrumbs } from '../staff-crumbs';
import { StaffRole } from '../staff-menu';
import { RowMenuItem } from '../row-menu';
import { ToastService } from '../toast';
import { daysUntil, shortDate, toDate } from '../assessment/allot';
import { DashIcon } from '../../msme/dashboard/dash-icon';
import { TextPipe, t } from '../../content/page-text';
import { cleanAddress } from '../address';
import { dateSpan, oneVisitRange } from '../site-assessment/site-assessment.api';
import { SamePanCount } from '../msme-profile/same-pan';
import { NewTab } from '../new-tab';
import { SideDrawer } from '../side-drawer';
import { LoginScopeService } from '../login-scope';
import { loadStylesheet } from '../lazy-stylesheet';

type Action = { kind: 'extend'; unit: Row; days: number } | { kind: 'stepBack'; unit: Row } | { kind: 'sendBack'; unit: Row };

const NO_COUNTS: MonitoringCounts = { NotStarted: 0, InProgress: 0, Qc: 0, Nc: 0, Rj: 0 };

/** Stages the page opens on: in progress, or the one the header bell asks for (?status=4 or 5). */
const DEFAULT_STATUS = 3;

/**
 * "Assessment Monitoring" for MasterAdmin and agencies. Port of Views/Monitoring/Index.cshtml
 * (Monitoring/GetList; for MasterAdmin also ExtendNcClosureDate, StepBackToAssessor and
 * SendBackToAgencyForReAllot). Paging and the search work on the loaded list, as before.
 * "Assessment Details" opens the new DA / SA review page (as before: SA once the status is above 7);
 * "View Profile" opens the staff MSME profile page.
 * <p>Consultancy ("Consultancy Monitoring"): Silver/Gold, tabs not started / in progress / quality check, milestone,
 * consultants and experts, BDS/HAP or progress-review dates; no NC closure filter and no master-admin actions (no NC
 * round; the step-back and send-back procedures are missing there). Surveillance ("Surveillance Monitoring"):
 * Surveillance No and surveillance dates; no duplicates column; "Extend NC Final Closure Date" also on the REJECTED tab,
 * as that portal's page offered it; no send back to the agency (procedure missing).</p>
 * <p>2026-11-17 (approved staff-10): the stages are clickable tiles with their counts; the level is optional (the API then
 * lists every level); agency and mode filters on the loaded list; a Due column (days left or overdue to the NC final closure
 * date, or to the scheduled assessment date of a unit not started), sortable; the row's actions in its menu.</p>
 * <p>2026-11-18 (approved monitoring design, the user's decisions "TAT and monitoring"): the stage cards add "Desktop N · Site N"
 * (Consultancy: per milestone) and the delayed cases; under the stage two sub-tabs Desktop assessment / Site assessment (Consultancy:
 * all milestones or one) with their counts; a date range whose meaning follows the stage (allotted / assessment / submitted /
 * NC raised / rejected on, filtered by the API); Clear All. In progress → Site assessment: the app's steps as chips (parameters
 * distributed, opening meeting conducted, submitted through the app) and "Submission pending through mobile app" (the level's
 * man-days), the row showing its steps. Quality check: delay chips from the Admin's TAT (Administration → TAT), rows highlighted
 * by delay and listed most delayed first; the Due column shows the TAT wherever a rule applies. Excel export of the filtered list.</p>
 */
/** 2026-12-11 (approved design): the progress chips' light fills, by step. */
const CHIP_TINT: Record<string, FilterChip['tint']> = { distributed: 'blue', opening: 'purple', submitted: 'green', pending: 'amber' };
/** The delay chips' light fills (on time green, then amber to red). */
const DELAY_TINT: Record<string, FilterChip['tint']> = { 'on-time': 'green', lt1: 'amber', '1-5': 'amber', '5-10': 'red', gt10: 'red' };

@Component({
  selector: 'zed-staff-monitoring',
  imports: [OwnAgenciesNote, ShowAllTick, FormsModule, PagerComponent, PageHead, ListCounts, DashIcon, ChipFilter, SamePanCount, TextPipe, PersonLink, SideDrawer],
  // 2026-12-08 (approved monitoring option A): the compact list and the case panel are styled in styles/_monitoring.scss (.mo-page).
  host: { class: 'list-v2 d-block mo-page' },
  templateUrl: './monitoring.html',
  styles: `
    .mo-hb { display: inline-flex; align-items: center; gap: 8px; }
    /* 2026-12-11: the stage tiles are compact (list-counts), with their own chevron. */
    .mo-filters { display: flex; flex-wrap: wrap; align-items: center; gap: 12px; padding: 12px 14px; margin-bottom: 14px; }
    .mo-filters > * { flex: 0 1 170px; min-width: 0; }
    /* 2026-11-27 (UI review: the consultancy placeholder was cut): the search takes the room left in the row. */
    .mo-filters .mo-q { flex: 1 1 320px; position: relative; }
    .mo-q svg { position: absolute; left: 12px; top: 50%; width: 16px; transform: translateY(-50%); fill: none; stroke: #6f8487; stroke-width: 2; }
    .mo-q input { padding-left: 36px; background-image: none !important; }
    /* 2026-12-11 (approved design): the drop-downs boxed with their name and an arrow; the dates in one box with a calendar icon. */
    .mo-sel { display: flex; align-items: center; margin: 0; min-height: 38px; border: 1px solid #c9d6d8; border-radius: 8px; background: #fff; padding-left: 10px; }
    .mo-sel:focus-within { border-color: var(--zt-mid2, #2a8a8c); box-shadow: 0 0 0 3px rgba(42, 138, 140, 0.15); }
    .mo-pre { flex: none; font-size: 12.5px; font-weight: 600; color: #6f8487; }
    .mo-sel select.form-select { flex: 1 1 auto; min-width: 0; border: 0 !important; box-shadow: none !important; background-color: transparent; font-weight: 500; padding-left: 6px;
      padding-right: 30px; background-image: url("data:image/svg+xml,%3csvg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 16 16'%3e%3cpath fill='none' stroke='%2324666b' stroke-linecap='round' stroke-linejoin='round' stroke-width='2' d='m2 5 6 6 6-6'/%3e%3c/svg%3e") !important;
      background-repeat: no-repeat !important; background-position: right 10px center !important; background-size: 12px 12px !important; }
    .mo-filters .mo-lv { flex: 0 1 170px; }
    /* 2026-12-13 (UI audit): room for "Organisation: All consultant organisations" (it was cut at every width). */
    .mo-filters .mo-ag { flex: 0 1 340px; }
    .mo-filters .mo-md { flex: 0 1 170px; }
    .mo-filters .mo-nc { display: flex; gap: 6px; flex: 0 0 auto; }
    .mo-nc input { width: 160px; }
    .mo-nc .btn { flex: none; }
    .mo-filters .mo-sort { flex: 0 0 auto; margin-left: auto; font-size: 13px; font-weight: 500; color: var(--zt-dark); }
    .mo-id { display: block; font-size: 11.5px; font-weight: 700; color: var(--zt-dark); }
    .mo-dupn { color: #6f8487; }
    .stack > div + div { margin-top: 6px; }
    .stack b { display: block; }
    .mo-role { display: block; font-size: 11px; font-weight: 600; text-transform: uppercase; letter-spacing: .03em; color: #6f8487; }
    .mo-dates abbr, th abbr { text-decoration: underline dotted; cursor: help; }
    /* 2026-12-16: a light tint, not a coloured stripe on the left (no accent lines). */ tr.mo-nc-open > td { background: #fdf3f1; }
    .mo-dupn.mo-dup { color: #c8473c; }
    .mo-due-h { border: 0; background: none; padding: 0; font: inherit; color: inherit; text-transform: inherit; letter-spacing: inherit; }
    .mo-due-h:focus-visible { outline: 2px solid var(--zt-mid2, #2a8a8c); outline-offset: 2px; }
    .mo-pop .modal-content { border: 0; border-radius: 14px; }
    .mo-pop .modal-title { font-size: 18px; font-weight: 700; color: var(--zt-ink, #173f44); }
    .mo-empty { padding: 28px 12px; text-align: center; color: #5f6f70; }
    .mo-chips { margin-bottom: 10px; }
    .mo-sec .mo-filters { padding: 0; margin: 0; }
    .mo-range { display: flex; align-items: center; gap: 4px; flex: 0 1 auto !important; min-height: 38px; border: 1px solid #c9d6d8; border-radius: 8px; background: #fff; padding: 0 6px 0 10px; }
    .mo-range:focus-within { border-color: var(--zt-mid2, #2a8a8c); box-shadow: 0 0 0 3px rgba(42, 138, 140, 0.15); }
    .mo-range svg { flex: none; width: 16px; fill: none; stroke: #6f8487; stroke-width: 1.8; }
    .mo-range input { width: 132px; border: 0 !important; box-shadow: none !important; padding: 4px 4px; background: transparent; }
    .mo-dash { color: #6f8487; }
    .mo-clear { border: 0; background: none; font-weight: 700; font-size: 13px; color: var(--zt-dark, #24666b); margin-left: auto; }
    .mo-pend { display: inline-block; margin-top: 4px; font-size: 11.5px; font-weight: 700; color: #c8473c; }
    .mo-rule { display: block; font-size: 11px; color: #6f8487; margin-top: 2px; }
    .mo-resp { display: table; margin-top: 4px; white-space: normal; }
    /* 2026-12-16 (Master Admin audit): no coloured stripe on the left of a late row (rule: tint, not accent lines). The due chip
       says how late; the row gets a light tint from 5 days late. */
    tr.mo-d3 > td, tr.mo-d4 > td { background: #fdf3f1; }
    /* 2026-11-21 (UI audit L3): the actions (⋮) stay on the right while the table scrolls sideways (tablets and phones). */
    .mo-act { position: sticky; right: 0; z-index: 2; }
    td.mo-act { background: #fff; }
    tr.mo-d3 > td.mo-act, tr.mo-d4 > td.mo-act { background: #fdf3f1; }
    @media (max-width: 991.98px) { .mo-act { box-shadow: -8px 0 8px -8px rgba(16, 61, 64, 0.35); } }
  `,
})
export class MonitoringPage {
  /** 2026-12-16: styles/_monitoring.scss, its own stylesheet (monitoring.css). */
  private readonly styles = loadStylesheet('monitoring');
  private readonly api = inject(MonitoringApi);
  private readonly router = inject(Router);
  private readonly newTab = inject(NewTab);
  private readonly toast = inject(ToastService);
  private readonly exporter = inject(TableExport);
  private readonly system = inject(ASSESSMENT_SYSTEM);
  protected readonly main = this.system === 'main';
  protected readonly consultancy = this.system === 'consultancy';
  /** Consultancy: a visit's first to last day (BDS, HAP). */
  protected readonly span = dateSpan;
  /** 2026-12-10: the one visit range of a milestone (BDS = HAP), else the older case's two. */
  protected readonly oneVisit = oneVisitRange;
  protected readonly surveillance = this.system === 'surveillance';
  protected readonly title = computed(() => this.consultancy ? t('staff.monitoring.consultancy.title', 'Consultancy Monitoring')
    : this.surveillance ? t('staff.monitoring.surveillance.title', 'Surveillance Monitoring') : t('staff.monitoring.title', 'Assessment Monitoring'));
  protected readonly crumbs = computed(() => staffCrumbs({ label: this.title() }));
  /** 2026-11-18: staff-10 has no subtitle (Consultancy keeps its line). */
  protected readonly subtitle = computed(() => this.consultancy ? t('staff.monitoring.consultancy.sub', 'Follow the handholding units by milestone stage.') : null);

  // V4: ZED-X is assessed on the main portal only.
  /** Consultancy: the handholding levels; else every level (Administration → Certification Levels, the Admin's too; 2026-11-08). */
  private readonly loginScope = inject(LoginScopeService);
  /** 2026-12-12: a scoped login's own levels only. */
  protected readonly levels = computed(() => (this.consultancy ? [...HANDHOLDING_LEVEL_CODES] : levelCodes()).filter((l) => this.loginScope.allowsLevel(l)));
  protected readonly levelName = levelName;
  protected readonly tabs: readonly { status: number; count: keyof MonitoringCounts }[] = this.consultancy
    ? [
        { status: 2, count: 'NotStarted' },
        { status: 3, count: 'InProgress' },
        { status: 5, count: 'Qc' },
      ]
    : [
        { status: 2, count: 'NotStarted' },
        { status: 3, count: 'InProgress' },
        { status: 5, count: 'Qc' },
        { status: 4, count: 'Nc' },
        { status: 7, count: 'Rj' },
      ];
  /** "No. of Days to Extend": 0 to 30, 0 chosen first, as the old pop-up. */
  /** 2026-12-11: 1 to 30 days (the old list's 0 changed nothing); the pop-up opens on "Select". */
  protected readonly extendDays = Array.from({ length: 30 }, (_, i) => i + 1);

  /** '' = every level. */
  protected readonly certification = signal('');
  protected readonly status = signal<number | null>(DEFAULT_STATUS);
  protected readonly ncClosingDate = signal('');
  protected readonly units = signal<Row[]>([]);
  protected readonly search = signal('');
  /** 2026-12-10: the unit's registered e-mail too, for the Master Admin, operation admins and dashboard logins (unit-email-search.ts). */
  protected readonly emails = new UnitEmailMatch(() => this.search());
  protected readonly agency = signal('');
  /**
   * 2026-12-22 (approved "Open cases by status" redesign): the agency of a linkage panel's "View all N cases in the list" (?agency=),
   * kept as the filter (and offered in it) even when the stage has none of its units, until another agency is chosen.
   */
  private readonly linkedAgency = signal('');
  protected readonly modeFilter = signal('');
  /** Due column: soonest first (1), latest first (-1), or the list's order (0). */
  protected readonly dueSort = signal<1 | -1 | 0>(1);
  protected readonly counts = signal<MonitoringCounts>(NO_COUNTS);
  /** 2026-11-18: the stage cards' counts per sub-section (null: the procedure's counts only). */
  protected readonly stages = signal<StageCount[] | null>(null);
  /** The sub-section chosen ('' = the first with cases), the date range, the step and delay chips. */
  protected readonly trackPick = signal('');
  protected readonly from = signal('');
  protected readonly to = signal('');
  protected readonly step = signal('');
  protected readonly delay = signal('');
  /** 2026-12-04 (the user): Non-conformance: the applicant's response ('' all, 'submitted', 'pending'; the API's NcResponse). */
  protected readonly ncResponse = signal('');
  protected readonly trackTabs = computed(() => trackTabs(this.system));
  protected readonly stepNames = computed(() => stepLabels(this.system));
  protected readonly stepOrder = STEP_ORDER;
  protected readonly delayClass = delayClass;
  protected readonly dateLabel = computed(() => dateLabel(this.status(), this.system));
  /** The stage tiles (clickable: they choose the stage), with their sub-sections and delayed cases. */
  /** 2026-12-11 (the user, approved design): each stage's total only, in its own colour; the Desktop/Site split is on the tabs below. */
  protected readonly stageCounts = computed<ListCount[]>(() => {
    const c = this.counts();
    const stages = this.stages();
    const fill: Record<keyof MonitoringCounts, ListCount['fill']> = { NotStarted: 'blue', InProgress: 'teal', Qc: 'purple', Nc: 'amber', Rj: 'red' };
    return this.tabs.map((tab) => {
      const s = stages?.find((x) => x.status === tab.status);
      return { key: String(tab.status), label: this.stageLabel(tab.status), value: s ? s.total : (c[tab.count] ?? 0), fill: fill[tab.count] };
    });
  });
  /** Agencies and modes of the loaded list, for the filters. */
  protected readonly agencies = computed(() => {
    const list = distinct(this.units().map((u) => [text(u, 'CertificationBodyUserId'), text(u, 'AgencyName') || text(u, 'CertificationBodyUserId')]));
    const linked = this.linkedAgency();
    return linked && !list.some((a) => a[0] === linked) ? [...list, [linked, linked] as [string, string]] : list;
  });
  /** 2026-12-12 (the user: "Only the respective fields should be visible from the above one"): the modes of the chosen agency's units. */
  protected readonly modes = computed(() => distinct(this.units().filter((u) => !this.agency() || text(u, 'CertificationBodyUserId') === this.agency())
    .map((u) => [text(u, 'ModeOfAssessment'), text(u, 'ModeOfAssessment')])));
  /** Another agency: a mode it has no unit in is cleared. */
  protected setAgency(value: string): void {
    this.agency.set(value ?? '');
    if (this.linkedAgency() && this.agency() !== this.linkedAgency()) this.dropLinkedAgency();
    if (this.modeFilter() && !this.modes().some((m) => m[0] === this.modeFilter())) this.modeFilter.set('');
  }
  /** The list searched and limited to the agency (before the sub-section). */
  private readonly base = computed(() => {
    const q = this.search().trim().toLowerCase();
    const agency = this.agency();
    return this.units().filter((u) =>
      (!agency || text(u, 'CertificationBodyUserId') === agency) &&
      (!q || Object.values(u).some((v) => v !== null && v !== undefined && String(v).toLowerCase().includes(q)) || this.emails.matches(u)));
  });
  /** The sub-tabs with their counts. */
  protected readonly tracks = computed(() => {
    const rows = this.base();
    return this.trackTabs().map((tab) => ({ ...tab, count: tab.key === 'all' ? rows.length : rows.filter((r) => trackOf(r, this.system) === tab.key).length }));
  });
  /** The chosen sub-section, else the first with cases (Consultancy: all milestones). */
  protected readonly track = computed(() => {
    const tabs = this.tracks();
    const picked = this.trackPick();
    if (picked && tabs.some((x) => x.key === picked)) return picked;
    return this.consultancy ? 'all' : (tabs.find((x) => x.count > 0) ?? tabs[0]).key;
  });
  private readonly trackRows = computed(() => {
    const track = this.track();
    const mode = track === 'site' ? this.modeFilter() : '';
    return this.base().filter((r) => (track === 'all' || trackOf(r, this.system) === track) && (!mode || text(r, 'ModeOfAssessment') === mode));
  });
  /** In progress → Site assessment (Consultancy: any milestone): the app's steps and the submission pending (man-days). */
  protected readonly showSteps = computed(() => this.status() === 3 && (this.consultancy || this.track() === 'site'));
  protected readonly stepFilter = computed<FilterChip[]>(() => {
    const rows = this.trackRows();
    return [{ key: '', label: t('staff.monitoring.stepChip.all.chip', 'All'), count: rows.length },
      ...stepChips(this.system).map((c) => ({ ...c, tint: CHIP_TINT[c.key], count: rows.filter((r) => this.inStep(r, c.key)).length }))];
  });
  /** Quality check: the delay chips (TAT). */
  protected readonly showDelays = computed(() => this.status() === 5);
  protected readonly delayFilter = computed<FilterChip[]>(() => {
    const rows = this.trackRows();
    return [{ key: '', label: t('staff.monitoring.delay.all.chip', 'All'), count: rows.length }, ...delayChips().map((c) => ({ ...c, tint: DELAY_TINT[c.key], count: rows.filter((r) => r['TatBucket'] === c.key).length }))];
  });
  /** 2026-12-04 (the user: "Add NC filters: Response Submitted by Applicant and Response Pending by Applicant"). */
  protected readonly showNcResponse = computed(() => !this.consultancy && this.status() === 4);
  protected readonly ncResponseFilter = computed<FilterChip[]>(() => {
    const rows = this.trackRows();
    return [{ key: '', label: t('staff.monitoring.ncResponse.all.chip', 'All'), count: rows.length },
      { key: 'submitted', tint: 'green' as const, label: t('staff.monitoring.ncResponse.submitted.chip', 'Response submitted by applicant'), count: rows.filter((r) => r['NcResponse'] === 'submitted').length },
      { key: 'pending', tint: 'amber' as const, label: t('staff.monitoring.ncResponse.pending.chip', 'Response pending by applicant'), count: rows.filter((r) => r['NcResponse'] === 'pending').length }];
  });
  protected readonly filtered = computed(() => !!(this.search() || this.certification() || this.agency() || this.modeFilter() || this.from() || this.to() || this.step() || this.delay() || this.ncResponse()));
  protected readonly shown = computed(() => {
    const step = this.showSteps() ? this.step() : '';
    const delay = this.showDelays() ? this.delay() : '';
    const response = this.showNcResponse() ? this.ncResponse() : '';
    const list = this.trackRows().filter((r) => (!step || this.inStep(r, step)) && (!delay || r['TatBucket'] === delay) && (!response || r['NcResponse'] === response));
    const dir = this.dueSort();
    if (!dir) return list;
    return list.sort((a, b) => {
      const x = this.dueDays(a), y = this.dueDays(b);
      return x === y ? 0 : x === null ? 1 : y === null ? -1 : (x - y) * dir;
    });
  });
  protected readonly view = new PagedView(() => this.shown(), 10);
  /** The Due / Delay column: shown when a unit of the list has a due date or a TAT (2026-11-21, audit item 7). */
  protected readonly showDue = computed(() => this.shown().some((r) => this.due(r) !== null || this.responseChip(r) !== null));
  // The server says so with each list; until the first list, the role decides, as the old page's header did
  // (MasterAdmin: "Assessment Dates / NC Closure Date").
  protected readonly canManage = signal(inject(AuthService).currentUser()?.roleId === 7);
  /** 2026-11-21 (Assessment Agency UI audit, item 7): an agency (or CO) login lists only its own units. */
  protected readonly ownUnitsOnly = inject(AuthService).currentUser()?.roleId === StaffRole.Agency;
  /** The Excel workbook is being made (the Export button says so). */
  protected readonly exporting = signal(false);
  private readonly route = inject(ActivatedRoute);
  protected readonly loading = signal(false);
  protected readonly error = signal('');
  protected readonly action = signal<Action | null>(null);
  protected readonly actionError = signal('');
  private request = 0;

  constructor() {
    // The header bell opens a stage: ?status=4 (NC closures overdue) or ?status=5 (quality check).
    const asked = Number(this.route.snapshot.queryParamMap.get('status'));
    if (this.tabs.some((x) => x.status === asked)) this.status.set(asked);
    // 2026-12-22: a linkage panel's "View all N cases in the list" opens on its agency (?agency=, with the status's stage when one
    // lists it); an agency's own login lists only its units anyway.
    const agency = (this.route.snapshot.queryParamMap.get('agency') ?? '').trim();
    if (agency && !this.ownUnitsOnly) {
      this.linkedAgency.set(agency);
      this.agency.set(agency);
    }
    void this.load();
  }

  protected setCertification(value: string): void {
    this.certification.set(value);
    void this.load();
  }

  protected setStatus(value: number): void {
    this.status.set(value);
    // 2026-11-21 (audit item 7): the address keeps the chosen stage (?status=), so a reload or a shared link opens it again.
    void this.router.navigate([], { relativeTo: this.route, queryParams: { status: value }, queryParamsHandling: 'merge', replaceUrl: true });
    this.ncClosingDate.set('');
    // The sub-section, chips and date range belong to the stage (the range's meaning follows it).
    this.trackPick.set('');
    this.step.set('');
    this.delay.set('');
    this.ncResponse.set('');
    this.from.set('');
    this.to.set('');
    void this.load();
  }

  protected pickTrack(key: string): void {
    this.trackPick.set(key);
    this.step.set('');
    this.delay.set('');
    this.ncResponse.set('');
  }

  protected setRange(which: 'from' | 'to', value: string): void {
    (which === 'from' ? this.from : this.to).set(value ?? '');
    const f = this.from(), to = this.to();
    if (!f || !to || f <= to) void this.load();
  }

  protected clearAll(): void {
    const reload = !!(this.certification() || this.from() || this.to());
    this.search.set('');
    this.certification.set('');
    this.agency.set('');
    if (this.linkedAgency()) this.dropLinkedAgency();
    this.modeFilter.set('');
    this.from.set('');
    this.to.set('');
    this.step.set('');
    this.delay.set('');
    this.ncResponse.set('');
    if (reload) void this.load();
  }

  /** Another agency than the linked one: the address no longer names it (a reload keeps the choice made). */
  private dropLinkedAgency(): void {
    this.linkedAgency.set('');
    void this.router.navigate([], { relativeTo: this.route, queryParams: { agency: null }, queryParamsHandling: 'merge', replaceUrl: true });
  }

  /** A row in a step chip (the pending chip: the API's SubmissionPending). */
  protected inStep(r: Row, key: string): boolean {
    return key === PENDING ? r['SubmissionPending'] === true : (r['Step'] ?? (this.consultancy ? 'distributed' : null)) === key;
  }

  protected exportList(): void {
    const columns = [
      t('staff.monitoring.export.column.zedId', 'ZED ID'), t('staff.monitoring.export.column.unit', 'Unit'), t('staff.monitoring.export.column.level', 'Level'),
      this.consultancy ? t('staff.monitoring.export.column.co', 'CO') : t('staff.monitoring.export.column.agency', 'Agency'),
      this.consultancy ? t('staff.monitoring.export.column.coId', 'CO ID') : t('staff.monitoring.export.column.agencyId', 'Agency ID'),
      t('staff.monitoring.export.column.subSection', 'Sub-section'), t('staff.monitoring.export.column.mode', 'Mode'),
      this.consultancy ? t('staff.monitoring.export.column.consultants', 'Consultants') : t('staff.monitoring.export.column.assessors', 'Assessors'),
      t('staff.monitoring.export.column.date', 'Date'), t('staff.monitoring.export.column.due', 'Due / Delay'), t('staff.monitoring.export.column.tatRule', 'TAT rule'),
      t('staff.monitoring.export.column.contact', 'Contact'), t('staff.monitoring.export.column.contactMobile', 'Contact mobile'),
      t('staff.monitoring.export.column.contactEmail', 'Contact e-mail'),
      ...(this.showNcResponse() ? [t('staff.monitoring.export.column.ncResponse', 'Applicant response')] : [])];
    const tabName = (r: Row) => this.trackTabs().find((x) => x.key === trackOf(r, this.system))?.label ?? '';
    const rows = this.shown().map((r) => [
      text(r, 'ZedId'), text(r, 'PUnitName'), this.levelName(text(r, 'Certification')), text(r, 'AgencyName'), text(r, 'CertificationBodyUserId'), tabName(r),
      text(r, 'ModeOfAssessment'), this.assessors(r).map((p) => [p.name, p.id].filter((x) => x).join(' ')).join(', '), shortDate(r['StageDate']) || text(r, 'SaAssessmentDate'),
      this.due(r)?.label ?? '', this.ruleText(r), text(r, 'UnitSpocName'), text(r, 'UnitSpocMobileNo'), text(r, 'UnitSpocEmailId'),
      ...(this.showNcResponse() ? [this.responseChip(r)?.label ?? ''] : []),
    ]);
    const status = this.status();
    const stage = this.tabs.some((x) => x.status === status) ? this.stageLabel(status!) : '';
    const title = this.title();
    this.exporting.set(true);
    void this.exporter.xlsx(`${title} ${stage}`.trim(), [{ name: stage || title, columns, rows }])
      .then(() => this.toast.success(t('staff.monitoring.toast.exported', 'Export ready'),
        t('staff.monitoring.toast.exportedText', '{count} units saved to Excel.', { count: rows.length })))
      .catch((err) => this.toast.error(t('staff.monitoring.toast.exportFailed', 'Export'), apiErrorMessage(err)))
      .finally(() => this.exporting.set(false));
  }

  /** The stage's name (tiles, export). */
  protected stageLabel(status: number): string {
    switch (status) {
      case 2: return t('staff.monitoring.stage.notStarted.label', 'Scheduled, not started');
      case 3: return this.consultancy ? t('staff.monitoring.stage.consultancyInProgress.label', 'Consultancy in progress')
        : this.surveillance ? t('staff.monitoring.stage.inProgress.label', 'In progress') : t('staff.monitoring.stage.assessmentInProgress.label', 'Assessment in progress');
      case 5: return t('staff.monitoring.stage.qualityCheck.label', 'Quality check');
      case 4: return t('staff.monitoring.stage.nc.label', 'Non-conformance');
      case 7: return t('staff.monitoring.stage.rejected.label', 'Rejected');
      default: return '';
    }
  }

  protected pickStage(key: string | undefined): void {
    const status = Number(key);
    if (this.tabs.some((x) => x.status === status)) this.setStatus(status);
  }

  protected toggleDueSort(): void {
    this.dueSort.set(this.dueSort() === 1 ? -1 : this.dueSort() === -1 ? 0 : 1);
  }

  protected async load(): Promise<void> {
    const request = ++this.request;
    this.loading.set(true);
    this.error.set('');
    try {
      const data = await firstValueFrom(
        this.api.list({
          certification: this.certification(),
          status: this.status(),
          ncClosingDate: !this.consultancy && this.status() === 4 ? this.ncClosingDate() || null : null,
          from: this.from() || null,
          to: this.to() || null,
        }),
      );
      if (request !== this.request) return;
      this.units.set(data.units ?? []);
      this.counts.set(data.counts ?? NO_COUNTS);
      this.stages.set(data.stages ?? null);
      this.canManage.set(!!data.canManage);
      if (this.agency() && !this.agencies().some((a) => a[0] === this.agency())) this.agency.set('');
      if (this.modeFilter() && !this.modes().some((m) => m[0] === this.modeFilter())) this.modeFilter.set('');
    } catch (err) {
      if (request === this.request) this.error.set(apiErrorMessage(err));
    } finally {
      if (request === this.request) this.loading.set(false);
    }
  }

  // ----- row helpers -----

  protected num(r: Row, field: string): number {
    return Number(r[field] ?? 0) || 0;
  }

  /** 2026-11-21 (UI audit W8): the unit's address without its empty parts ("Block:- ,"). */
  protected address(r: Row): string {
    return cleanAddress(r['UnitAddress']);
  }

  protected col(r: Row, field: string): string {
    return text(r, field);
  }

  protected highlighted(r: Row): boolean {
    const cs = this.num(r, 'CertificationStatus');
    return this.num(r, 'NcStatus') === 2 && (cs === 4 || cs === 14);
  }

  /** 2026-12-15 (the user): the assessment date's label says its mode ("Onsite assessment" / "Remote assessment"). */
  protected assessmentLabel(r: Row): string {
    const m = text(r, 'ModeOfAssessment');
    if (!this.surveillance && m === 'Onsite Assessment') return t('staff.monitoring.row.onsiteAssessmentOn', 'Onsite assessment');
    if (!this.surveillance && m === 'Remote Assessment') return t('staff.monitoring.row.remoteAssessmentOn', 'Remote assessment');
    return t('staff.monitoring.row.assessmentOn', 'Assessment');
  }

  protected mode(r: Row): string {
    const m = text(r, 'ModeOfAssessment');
    if (this.surveillance) return m;
    return m === 'Remote Assessment' ? t('staff.monitoring.mode.remote.chip', 'Remote')
      : m === 'Onsite Assessment' ? t('staff.monitoring.mode.onsite.chip', 'Onsite') : t('staff.monitoring.mode.desktop.chip', 'Desktop');
  }

  /**
   * The case's assessors. 2026-12-04 (Master Admin audit): main and surveillance say each one's role, and one person who is both
   * the desktop and the site assessor shows once ("Desktop & site") instead of twice with nothing to tell the lines apart.
   */
  protected assessors(r: Row): { name: string; id: string; role?: string }[] {
    if (this.consultancy) {
      // 2026-12-08 (option A on Consultancy): each consultant says what they are, as on the main portal.
      const list: { name: string; id: string; role?: string }[] = [
        { name: text(r, 'SiteAssessorName'), id: text(r, 'SiteAssessorId'), role: t('staff.monitoring.consultantRole.lead', 'Lead consultant') },
        { name: text(r, 'CoAssessorName'), id: text(r, 'CoAssessorId'), role: t('staff.monitoring.consultantRole.co', 'Co-consultant') },
        { name: text(r, 'TechExpertName'), id: text(r, 'TechExpert'), role: t('staff.monitoring.consultantRole.expert', 'Technical expert') },
      ];
      return list.filter((p) => p.name || p.id);
    }
    return caseAssessors(r);
  }

  /** 2026-12-24 (agency audit): who must act on a case that is allotted but not started (MonitoringInsights.WaitingOn); '' otherwise. */
  protected waitingOn(r: Row): string {
    switch (r['WaitingOn']) {
      case 'zedTeam': return t('staff.monitoring.waitingOn.zedTeam', 'Declined by the agency. The ZED team has to allot it again.');
      case 'agencyDesktop': return t('staff.monitoring.waitingOn.agencyDesktop', 'The agency has to allot a desktop assessor.');
      case 'agencySite': return t('staff.monitoring.waitingOn.agencySite', 'The agency has to allot the site assessor.');
      case 'assessorDeclined': return t('staff.monitoring.waitingOn.assessorDeclined', 'Declined by the assessor. The agency has to re-allot it.');
      case 'assessor': return t('staff.monitoring.waitingOn.assessor', 'Waiting for the assessor to accept.');
      default: return '';
    }
  }

  /**
   * Days to the unit's deadline from the dates the list has: the NC final closure date (NC stage; surveillance also rejected;
   * master admin only, as the API gives it), or the scheduled assessment date of a unit not started. Null otherwise.
   */
  protected dueDays(r: Row): number | null {
    // 2026-11-18: the TAT (Administration → TAT) wherever a rule applies.
    const tat = tatDaysLeft(r);
    if (tat !== null) return tat;
    const status = this.status();
    if ((status === 4 || (this.surveillance && status === 7)) && r['NcFinalClosureDt']) return daysUntil(r['NcFinalClosureDt']);
    if (status === 2 && !this.consultancy && r['SaAssessmentDate']) return daysUntil(r['SaAssessmentDate']);
    return null;
  }

  /** The applicant's response to the open NC: submitted (with its date) or pending; none outside the NC stage. */
  protected responseChip(r: Row): { label: string; cls: string } | null {
    if (r['NcResponse'] === 'submitted') {
      const on = shortDate(r['NcResponseOn']);
      return { label: on ? t('staff.monitoring.ncResponse.submittedOn.chip', 'Response submitted on {date}', { date: on })
        : t('staff.monitoring.ncResponse.submittedRow.chip', 'Response submitted'), cls: 'is-good' };
    }
    return r['NcResponse'] === 'pending' ? { label: t('staff.monitoring.ncResponse.pendingRow.chip', 'Response pending'), cls: 'is-warn' } : null;
  }

  /**
   * 2026-12-17 (certification e2e: "Days allowed in Quality check (DV) pending" read oddly): the TAT rule under the due chip. A
   * status's own TAT is worded here (Administration → Texts); a relation keeps the name the Admin gave it.
   */
  protected ruleText(r: Row): string {
    const status = text(r, 'TatRuleStatus');
    return status ? t('staff.monitoring.tatRule.status', 'Time allowed at "{status}"', { status }) : text(r, 'TatRule');
  }

  protected due(r: Row): { label: string; cls: string } | null {
    if (typeof r['TatLabel'] === 'string' && r['TatLabel']) {
      const b = r['TatBucket'];
      return { label: r['TatLabel'], cls: b === 'on-time' ? 'is-good' : b === 'lt1' || b === '1-5' ? 'is-warn' : 'is-bad' };
    }
    const d = this.dueDays(r);
    if (d === null) return null;
    if (d < 0) return { label: d === -1 ? t('staff.monitoring.due.overdueDay.chip', 'Overdue {count} day', { count: -d })
      : t('staff.monitoring.due.overdueDays.chip', 'Overdue {count} days', { count: -d }), cls: 'is-bad' };
    if (d === 0) return { label: t('staff.monitoring.due.today.chip', 'Due today'), cls: 'is-warn' };
    return { label: d === 1 ? t('staff.monitoring.due.dayLeft.chip', '{count} day left', { count: d })
      : t('staff.monitoring.due.daysLeft.chip', '{count} days left', { count: d }), cls: d <= 5 ? 'is-warn' : '' };
  }

  protected readonly shortDate = shortDate;

  // ----- 2026-12-08 (approved monitoring option A): the compact row and the case panel -----

  /** The case open in the side panel. */
  protected readonly opened = signal<Row | null>(null);
  protected readonly trackOf = (r: Row) => trackOf(r, this.system);
  /** The panel's line under the unit: the stage and the sub-section. */
  protected readonly caseSubtitle = computed(() => {
    const status = this.status();
    const stage = status === null ? '' : this.stageLabel(status);
    const tab = this.trackTabs().find((x) => x.key === this.track())?.label ?? '';
    return [stage, tab].filter((x) => x).join(' · ');
  });

  protected openCase(r: Row): void {
    this.opened.set(r);
  }

  /** A click on the row opens the panel; a click on a link or button of the row does its own thing. */
  protected rowClick(e: Event, r: Row): void {
    const target = e.target as HTMLElement | null;
    if (target?.closest('a, button, input, select, label')) return;
    this.opened.set(r);
  }

  /** "District, State" from the unit's address (the procedures end it with district, state and PIN); else the address. */
  protected place(r: Row): string {
    const parts = String(r['UnitAddress'] ?? '').split(',').map((p) => p.trim());
    while (parts.length && (!parts[parts.length - 1] || /^\d{6}$/.test(parts[parts.length - 1]))) parts.pop();
    const tail = parts.slice(-2).filter((p) => p && !/^[-–.]+$/.test(p) && !p.includes(':'));
    return tail.length === 2 ? tail.join(', ') : this.address(r);
  }

  /** The row's step: done, the one it waits for ("now"), or to do. Step is the last step done (the chips say "… conducted"). */
  protected dot(r: Row, step: string): 'done' | 'now' | 'todo' {
    // Consultancy: a milestone in progress has its consultants allotted (the step chips count it so, inStep).
    const at = STEP_ORDER.indexOf(String(r['Step'] ?? (this.consultancy ? 'distributed' : '')) as (typeof STEP_ORDER)[number]);
    const i = STEP_ORDER.indexOf(step as (typeof STEP_ORDER)[number]);
    return i <= at ? 'done' : i === at + 1 ? 'now' : 'todo';
  }

  /** The step the case waits for (null: all done). */
  protected waiting(r: Row): string | null {
    const step = STEP_ORDER.find((st) => this.dot(r, st) === 'now');
    return step ? this.stepNames()[step] : null;
  }

  protected stepsAria(r: Row): string {
    const w = this.waiting(r);
    return w ? t('staff.monitoring.row.stepsAria', 'Steps: waiting for {step}', { step: w }) : t('staff.monitoring.row.allSteps', 'All steps done');
  }

  /** The panel's "Waiting for": the step (site assessment in progress), else the stage. */
  protected panelWaiting(r: Row): string {
    if (this.showSteps()) return this.waiting(r) ?? t('staff.monitoring.row.allSteps', 'All steps done');
    const rc = this.responseChip(r);
    if (rc) return rc.label;
    const status = this.status();
    return status === null ? '—' : this.stageLabel(status);
  }

  /** The people column's head: agency (CO) and assessors (consultants); an agency's (CO's) own login: its people only. */
  protected readonly whoHeader = computed(() => this.consultancy
    ? this.ownUnitsOnly ? t('staff.monitoring.column.consultants', 'Consultants') : t('staff.monitoring.column.coConsultants', 'CO · Consultants')
    : this.ownUnitsOnly ? t('staff.monitoring.column.assessor', 'Assessor') : t('staff.monitoring.column.agencyAssessor', 'Agency · Assessor'));
  protected readonly panelPeopleTitle = computed(() => this.consultancy
    ? this.ownUnitsOnly ? t('staff.monitoring.panel.consultants', 'Consultants') : t('staff.monitoring.panel.coConsultants', 'Consultant organisation and consultants')
    : this.ownUnitsOnly ? t('staff.monitoring.panel.assessors', 'Assessors') : t('staff.monitoring.panel.agencyAssessors', 'Agency and assessors'));
  /** The first action's name: the milestone review (Consultancy) or the assessment details. */
  protected readonly detailsLabel = computed(() => this.consultancy ? t('staff.monitoring.menu.viewDetails.label', 'View details')
    : t('staff.monitoring.menu.assessmentDetails.label', 'Assessment details'));

  /** Two letters for a person's badge. */
  protected initials(name: string): string {
    const words = name.replace(/[^\p{L}\p{N}\s]/gu, ' ').trim().split(/\s+/).filter((w) => w);
    return (words.length > 1 ? words[0][0] + words[1][0] : (words[0] ?? '').slice(0, 2)).toUpperCase();
  }

  /** The panel's further actions (the Master Admin's per stage): the row menu without details and profile. */
  protected moreActions(r: Row): RowMenuItem[] {
    return this.menu(r).filter((m) => m.key !== 'details' && m.key !== 'profile');
  }

  /**
   * 2026-12-11 (the user: the old page's "Extend NC Final Closure Date" / "Step back to NC0" buttons on the NC row): the NC actions
   * stay on the row too, under the two icons (Master Admin only, as the side panel's).
   */
  protected rowActions(r: Row): RowMenuItem[] {
    return this.moreActions(r).filter((m) => m.key === 'extend' || m.key === 'stepBack');
  }

  /** The NC final closure date after extending it by the chosen days ('' until days are chosen or without a date). */
  protected extendedDate(a: Action): string {
    if (a.kind !== 'extend' || !(Number(a.days) >= 1)) return '';
    const d = toDate(a.unit['NcFinalClosureDt']);
    if (!d) return '';
    d.setDate(d.getDate() + Number(a.days));
    // As shortDate, from the local date (toISOString would give the day before in India).
    return d.toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric' });
  }

  /**
   * 2026-12-29 (the user: "Only you provide the option to reset the assessment in master admin"): from the allotment to the
   * agency's quality check, non-conformance included; on Main and Surveillance (not Consultancy).
   */
  protected canSendBack(r: Row): boolean {
    if (this.consultancy) return false;
    const cs = this.num(r, 'CertificationStatus');
    // 2026-12-18 (Admin review): a case at 8 / 9 is at its visit whatever its level (Bronze Desktop+Onsite too); the server
    // checks the case's own flow (CaseSiteLevelAsync).
    // Surveillance: 8 still waits for the agency's allotment.
    return [8, 9, 13, 14, 15].includes(cs) && !(this.surveillance && cs === 8);
  }

  protected profileLink(r: Row): string {
    return `/staff/msme-profile/${encodeURIComponent(String(r['ZedId'] ?? ''))}`;
  }

  /** The review page of the unit: the site assessment page once the site stage started (status above 7). */
  protected detailsLink(r: Row): string {
    const zedId = encodeURIComponent(String(r['ZedId'] ?? ''));
    const cert = encodeURIComponent(String(r['Certification'] ?? ''));
    // Consultancy: the milestone review page of the unit's current milestone.
    if (this.consultancy) return `/staff/consultancy/milestones/${zedId}/${cert}`;
    const page = this.num(r, 'CertificationStatus') > 7 ? 'sa-details' : 'da-details';
    return `/staff/assessment/${page}/${zedId}/${cert}`;
  }

  /** The row's actions: as its old buttons (the master admin's per stage). */
  menu(r: Row): RowMenuItem[] {
    const items: RowMenuItem[] = [
      { key: 'details', label: this.detailsLabel(), icon: 'eye' },
      { key: 'profile', label: t('staff.monitoring.menu.profile.label', 'View MSME profile'), icon: 'people' },
    ];
    if (this.canManage() && !this.consultancy) {
      const status = this.status();
      if (status === 4 || (this.surveillance && status === 7)) items.push({ key: 'extend', label: t('staff.monitoring.menu.extend.label', 'Extend NC final closure date'), icon: 'history' });
      if (status === 4) items.push({ key: 'stepBack', label: t('staff.monitoring.menu.stepBack.label', 'Step back to NC{round}', { round: this.num(r, 'NcCount') - 1 }), icon: 'refresh', danger: true });
      if (this.canSendBack(r)) items.push({ key: 'sendBack', label: t('staff.monitoring.menu.reset.label', 'Reset assessment'), icon: 'refresh', danger: true });
    }
    return items;
  }

  protected act(r: Row, key: string): void {
    // The confirmation pop-up opens without the side panel over it.
    if (key !== 'details' && key !== 'profile') this.opened.set(null);
    switch (key) {
      case 'details': this.newTab.open(this.detailsLink(r)); break;
      case 'profile': this.newTab.open(this.profileLink(r)); break;
      case 'extend': this.open({ kind: 'extend', unit: r, days: 0 }); break;
      case 'stepBack': this.open({ kind: 'stepBack', unit: r }); break;
      case 'sendBack': this.open({ kind: 'sendBack', unit: r }); break;
    }
  }

  // ----- master admin actions -----

  protected open(a: Action): void {
    this.actionError.set('');
    this.action.set(a);
  }

  protected close(): void {
    this.action.set(null);
  }

  protected async submit(a: Action): Promise<void> {
    // The API extends by 1 to 30 days; 0 (the old default) would change nothing.
    if (a.kind === 'extend' && !(Number(a.days) >= 1 && Number(a.days) <= 30)) {
      this.actionError.set(t('staff.monitoring.extend.daysError', 'Please select the number of days (1 to 30).'));
      return;
    }
    const zedId = String(a.unit['ZedId']);
    const certification = String(a.unit['Certification']);
    this.loading.set(true);
    this.actionError.set('');
    try {
      const res = await firstValueFrom(
        a.kind === 'extend'
          ? this.api.extendNcClosure(zedId, certification, Number(a.days))
          : a.kind === 'stepBack'
            ? this.api.stepBackNc(zedId, certification)
            : this.api.sendBackToAgency(zedId, certification),
      );
      this.action.set(null);
      this.toast.success(zedId, res.message);
    } catch (err) {
      this.actionError.set(apiErrorMessage(err));
      return;
    } finally {
      this.loading.set(false);
    }
    await this.load();
  }
}

function text(r: Row, field: string): string {
  const v = r[field];
  return v === null || v === undefined ? '' : String(v);
}

/** Unique [value, label] pairs by value (empty values left out), by label. */
function distinct(pairs: string[][]): [string, string][] {
  const map = new Map<string, string>();
  for (const [v, l] of pairs) if (v && !map.has(v)) map.set(v, l);
  return [...map.entries()].sort((a, b) => a[1].localeCompare(b[1]));
}
