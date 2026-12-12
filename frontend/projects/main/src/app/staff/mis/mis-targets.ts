import { DatePipe } from '@angular/common';
import { HttpClient } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { MessageResponse, apiErrorMessage } from '@zed/shared';
import { Observable, firstValueFrom } from 'rxjs';
import { TextPipe, t } from '../../content/page-text';
import { PageHead } from '../../msme/shared/page-head';
import { ConfirmService } from '../confirm-dialog';
import { SideDrawer } from '../side-drawer';
import { staffCrumbs } from '../staff-crumbs';
import { MisCardsAdmin } from './mis-cards-admin';
import { MisEntriesDrawer, MisEntriesTarget } from './mis-entries-drawer';
import { MisOwnerLinks } from './mis-owner-links';
import { MisTargetsDrawer } from './mis-targets-drawer';
import { MisTargetsGrid } from './mis-targets-grid';
import { MisUploadDrawer } from './mis-upload-drawer';
import {
  MIS_TARGETS_API, MisDirection, MisOption, MisTargetsSet, directionText, fyLabel, kindText, misAmount, monthLabel, ragLimitsText,
  scopeText, unitText,
} from './mis.api';
import { MisUi } from './mis-ui';

export interface MisGoal { goalId: number; code: string; name: string; sortOrder: number; isActive: boolean }
export interface MisIndicator {
  indicatorId: number; goalId: number; code: string; name: string; kind: string; measure: string | null; unit: string; targetScope: string;
  ownerId: number | null; ownerName: string | null; greenAt: number; amberAt: number; sortOrder: number; isActive: boolean;
  /** 2026-12-09 (0155): 'Higher' or 'Lower' is better. */
  direction?: MisDirection;
}
export interface MisOwner { ownerId: number; userId: string | null; name: string; designation: string | null; email: string | null; mobileNo: string | null; isActive: boolean; indicators: number }

/** GET api/staff/mis-targets (MisTargetsController.PageResponse). */
export interface MisTargetsResponse {
  goals: MisGoal[];
  indicators: MisIndicator[];
  owners: MisOwner[];
  measures: { code: string; name: string; unit: string; counts: string; aggregate?: string }[];
  users: { userId: string; userName: string | null; roleId: number; email: string | null; mobileNo: string | null }[];
  states: MisOption[];
  settings: { monthlyMail: boolean; freezeDay: number; freezeDaySet?: boolean };
  snapshots: { monthStart: string; frozenOn: string; frozenBy: string; mailedOn: string | null }[];
  freezableMonths: string[];
  fys: number[];
  currentFy: number;
  isAdmin: boolean;
  /** 2026-12-09 (setup checklist): per financial year, the active indicators with a target and all of them. */
  targetsSet?: MisTargetsSet[] | null;
  /** 2026-12-12 (redesign): each indicator's target of the current financial year (all India; a state-wise one: its states together). */
  yearTargets?: { indicatorId: number; year: number | null }[] | null;
}

type Tab = 'indicators' | 'grid' | 'cards' | 'goals' | 'owners' | 'snapshots';

interface GoalForm { kind: 'goal'; id: number | null; code: string; name: string; sortOrder: number; isActive: boolean }
interface IndicatorForm {
  kind: 'indicator'; id: number | null; goalId: number | null; code: string; name: string; indicatorKind: string; measure: string; unit: string;
  targetScope: string; ownerId: number | null; greenAt: number; amberAt: number; sortOrder: number; isActive: boolean; direction: MisDirection;
}
interface OwnerForm { kind: 'owner'; id: number | null; hasLogin: boolean; userId: string; name: string; designation: string; email: string; mobileNo: string; isActive: boolean }
type EditForm = GoalForm | IndicatorForm | OwnerForm;

/**
 * 2026-12-03 (approved MIS module): Admin → MIS Targets (and a login given "Edit targets"). The goals and their indicators, each
 * counted by the portal (a named measure across the main, consultancy and surveillance databases) or entered by its owner; per
 * indicator its target per financial year (national or per state, for the year or by quarter or month), its owner and its RAG
 * limits. The owners: a portal login (it gets My Targets) or a person without one (name, designation, e-mail, mobile: the monthly
 * mail; an editor enters its values here, the record shows who). 2026-12-05 (migration 0141): the programme cards, the monthly
 * Excel upload of the owners' values and the owners' monthly e-mail links (in the snapshot tab). The Admin also switches the monthly mail on or off, sets the day the
 * job freezes the previous month and can freeze a past month that has no snapshot. Every form opens in the right panel.
 * 2026-12-09 (MIS improvements, 0155): the Targets grid tab and "Upload targets (Excel)"; a setup checklist (targets of the year,
 * owners, freeze day, first month frozen) until all four are done; each indicator higher or lower is better (its RAG limits read so).
 */
@Component({
  selector: 'zed-mis-targets',
  imports: [PageHead, TextPipe, FormsModule, RouterLink, DatePipe, SideDrawer, MisTargetsDrawer, MisEntriesDrawer, MisCardsAdmin, MisOwnerLinks, MisUploadDrawer, MisTargetsGrid],
  templateUrl: './mis-targets.html',
  styleUrl: './mis-targets.scss',
  hostDirectives: [MisUi],
})
export class MisTargetsPage {
  private readonly http = inject(HttpClient);
  private readonly confirms = inject(ConfirmService);
  private readonly route = inject(ActivatedRoute);

  protected readonly crumbs = computed(() => staffCrumbs({ label: t('staff.mis.targets.crumb', 'MIS Targets') }));
  protected readonly data = signal<MisTargetsResponse | null>(null);
  protected readonly tab = signal<Tab>('indicators');
  protected readonly loading = signal(false);
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly success = signal('');
  protected readonly formError = signal('');
  protected readonly editing = signal<EditForm | null>(null);
  protected readonly targetsOf = signal<MisIndicator | null>(null);
  protected readonly entriesOf = signal<MisEntriesTarget | null>(null);
  /** 2026-12-05 (0141): the monthly Excel upload's panel. */
  protected readonly uploading = signal(false);
  /** 2026-12-09: "Upload targets (Excel)"'s panel, and the financial year of the grid and the checklist. */
  protected readonly uploadingTargets = signal(false);
  protected readonly fy = signal(0);
  protected settings = { monthlyMail: false, freezeDay: 1 };
  protected freezeMonth = '';

  protected readonly api = MIS_TARGETS_API;
  protected readonly kindText = kindText;
  protected readonly scopeText = scopeText;
  protected readonly unitText = unitText;
  protected readonly monthLabel = monthLabel;
  protected readonly directionText = directionText;
  protected readonly ragLimitsText = ragLimitsText;
  protected readonly amount = misAmount;
  protected readonly fyText = fyLabel;
  /** 2026-12-12 (approved redesign): the Indicators tab's search and goal filter. */
  protected readonly search = signal('');
  protected readonly goalFilter = signal(0);

  protected readonly tabs = computed(() => {
    const d = this.data();
    return [
      { key: 'indicators' as Tab, label: t('staff.mis.targets.tab.indicators', 'Indicators'), count: d ? d.indicators.length : null },
      { key: 'grid' as Tab, label: t('staff.mis.targets.tab.grid', 'Targets grid'), count: null },
      { key: 'cards' as Tab, label: t('staff.mis.dashboard.tab.cards', 'Programme cards'), count: null },
      { key: 'goals' as Tab, label: t('staff.mis.targets.tab.goals', 'Goals'), count: d ? d.goals.length : null },
      { key: 'owners' as Tab, label: t('staff.mis.targets.tab.owners', 'Owners'), count: d ? d.owners.length : null },
      { key: 'snapshots' as Tab, label: t('staff.mis.targets.tab.snapshots', 'Monthly snapshot and mail'), count: null },
    ];
  });

  /** The indicators under their goals (the goals' order). */
  protected readonly byGoal = computed(() => {
    const d = this.data();
    if (!d) return [];
    return [...d.goals].sort((a, b) => a.sortOrder - b.sortOrder || a.name.localeCompare(b.name)).map((g) => ({
      goal: g,
      indicators: d.indicators.filter((i) => i.goalId === g.goalId).sort((a, b) => a.sortOrder - b.sortOrder || a.name.localeCompare(b.name)),
    }));
  });

  /** The goals with the indicators that match the search and the goal picked (goals with none left out). */
  protected readonly shownGoals = computed(() => {
    const q = this.search().trim().toLowerCase();
    const goal = this.goalFilter();
    return this.byGoal()
      .filter((g) => !goal || g.goal.goalId === goal)
      .map((g) => ({ goal: g.goal, indicators: g.indicators.filter((i) => !q || i.name.toLowerCase().includes(q) || i.code.toLowerCase().includes(q)) }))
      .filter((g) => g.indicators.length > 0);
  });

  /** The goals without an indicator (named once under the table). */
  protected readonly emptyGoals = computed(() => this.byGoal().filter((g) => !g.indicators.length).map((g) => g.goal.name));

  protected readonly doneCount = computed(() => (this.checklist() ?? []).filter((s) => s.done).length);

  /**
   * 2026-12-09: the setup checklist, each item with the tab that does it; null once all four are done (the strip hides). Targets: the
   * active indicators with a target of the grid's financial year.
   */
  protected readonly checklist = computed(() => {
    const d = this.data();
    if (!d) return null;
    const set = d.targetsSet?.find((x) => x.fyStart === (this.fy() || d.currentFy)) ?? null;
    const items = [
      {
        done: !!set && set.indicators > 0 && set.withTarget >= set.indicators, tab: 'grid' as Tab, key: 'targets',
        title: t('staff.mis.setup.targetsTitle', 'Set the targets'), button: t('staff.mis.targets.tab.grid', 'Targets grid'),
        text: t('staff.mis.setup.targets', 'Targets set: {n} of {total} indicators for {fy}', { n: set?.withTarget ?? 0, total: set?.indicators ?? 0, fy: fyLabel(this.fy() || d.currentFy) }),
      },
      {
        done: d.owners.some((o) => o.isActive), tab: 'owners' as Tab, key: 'owners', title: t('staff.mis.setup.ownersTitle', 'Add the owners'),
        button: t('staff.mis.targets.tab.owners', 'Owners'),
        text: d.owners.length ? t('staff.mis.setup.ownersCount', '{n} owners added', { n: d.owners.length }) : t('staff.mis.setup.ownersNone', 'No owner yet'),
      },
      {
        done: !!d.settings.freezeDaySet, tab: 'snapshots' as Tab, key: 'freezeDay', title: t('staff.mis.setup.freezeDayTitle', 'Set the freeze day'),
        button: t('staff.mis.setup.freezeDayButton', 'Snapshot settings'), text: t('staff.mis.setup.freezeDayText', 'The day each month is kept as it is'),
      },
      {
        done: d.snapshots.length > 0, tab: 'snapshots' as Tab, key: 'frozen', title: t('staff.mis.setup.frozenTitle', 'Freeze the first month'),
        button: t('staff.mis.setup.frozenButton', 'Freeze a month'),
        text: d.snapshots.length ? t('staff.mis.setup.frozen', 'First month frozen') : t('staff.mis.setup.frozenNone', 'No month frozen yet'),
      },
    ];
    return items.every((i) => i.done) ? null : items;
  });

  constructor() {
    const tab = this.route.snapshot.queryParamMap.get('tab') as Tab | null;
    if (tab && ['indicators', 'grid', 'cards', 'goals', 'owners', 'snapshots'].includes(tab)) this.tab.set(tab);
    void this.load();
  }

  protected yearTarget(id: number): number | null {
    return this.data()?.yearTargets?.find((x) => x.indicatorId === id)?.year ?? null;
  }

  /**
   * 2026-12-12 (approved redesign): the RAG limits as a three-colour strip, red / amber / green from low to high (higher is better) or
   * green / amber / red (lower is better), each band as wide as its share of the scale; `long` writes the status words.
   */
  protected ragBands(greenAt: number, amberAt: number, direction: string | null | undefined, long = false): { rag: string; flex: number; text: string }[] {
    const g = Math.max(0, Number(greenAt) || 0), a = Math.max(0, Number(amberAt) || 0);
    const word = (rag: string, short: string) => (long ? (rag === 'green' ? t('staff.mis.rag.green', 'On track') : rag === 'amber' ? t('staff.mis.rag.amber', 'Watch') : t('staff.mis.rag.red', 'Behind')) : short);
    if (direction === 'Lower') {
      const top = Math.max(a, g) * 1.25 || 1;
      return [
        { rag: 'green', flex: Math.max(g, 1), text: word('green', `≤${g}`) },
        { rag: 'amber', flex: Math.max(a - g, 1), text: word('amber', `${a}`) },
        { rag: 'red', flex: Math.max(top - a, 1), text: word('red', `>${a}`) },
      ];
    }
    const top = Math.max(a, g) * 1.3 || 1;
    return [
      { rag: 'red', flex: Math.max(a, 1), text: word('red', `<${a}`) },
      { rag: 'amber', flex: Math.max(g - a, 1), text: word('amber', `${a}`) },
      { rag: 'green', flex: Math.max(top - g, 1), text: word('green', `${g}+`) },
    ];
  }

  protected initials(name: string): string {
    return name.split(/[\s.]+/).filter(Boolean).slice(0, 2).map((w) => w[0]!.toUpperCase()).join('');
  }

  protected editSubtitle(f: EditForm): string {
    if (f.kind === 'goal') return t('staff.mis.targets.form.goalSubtitle', 'A group of indicators on the dashboard');
    if (f.kind === 'indicator') return f.id ? `${f.name} · ${f.code}` : t('staff.mis.targets.form.indicatorSubtitle', 'A figure on the MIS dashboard');
    return f.id ? f.name : t('staff.mis.targets.form.ownerSubtitle', 'Gives the figures of their indicators');
  }

  protected async load(): Promise<void> {
    this.loading.set(true);
    this.error.set('');
    try {
      const d = await firstValueFrom(this.http.get<MisTargetsResponse>(MIS_TARGETS_API));
      this.data.set(d);
      this.settings = { monthlyMail: d.settings.monthlyMail, freezeDay: d.settings.freezeDay };
      if (!this.fy()) this.fy.set(d.currentFy);
      this.freezeMonth = d.freezableMonths[0] ?? '';
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.loading.set(false);
    }
  }

  protected measureName(code: string | null): string {
    return this.data()?.measures.find((m) => m.code === code)?.name ?? code ?? '';
  }

  /** The Counted column's second line: what the portal counts when it is not the indicator's own name, else the unit. */
  protected countedSub(i: MisIndicator): string {
    if (i.kind !== 'System') return unitText(i.unit);
    const name = this.measureName(i.measure);
    return name.trim().toLowerCase() === i.name.trim().toLowerCase() ? unitText(i.unit) : name;
  }

  /** How an indicator's measure adds up ("Sum", "Ratio", "Latest"); an owner-entered one adds up. */
  protected aggregateOf(i: MisIndicator): string {
    return i.kind === 'System' ? this.data()?.measures.find((m) => m.code === i.measure)?.aggregate ?? 'Sum' : 'Sum';
  }

  /**
   * The direction picked in the form: the limits that still read the other way are turned (100 / 80 higher → 100 / 120 lower, and
   * back).
   */
  protected setDirection(f: IndicatorForm, direction: MisDirection): void {
    f.direction = direction;
    if (direction === 'Lower' && Number(f.amberAt) <= Number(f.greenAt)) f.amberAt = Number(f.greenAt) === 100 ? 120 : Math.min(1000, 2 * Number(f.greenAt) - Number(f.amberAt));
    if (direction === 'Higher' && Number(f.amberAt) >= Number(f.greenAt)) f.amberAt = Number(f.greenAt) === 100 ? 80 : Math.max(0, 2 * Number(f.greenAt) - Number(f.amberAt));
  }

  protected measureCounts(code: string): string {
    return this.data()?.measures.find((m) => m.code === code)?.counts ?? '';
  }

  protected userLabel(u: { userId: string; userName: string | null }): string {
    return u.userName ? `${u.userName} (${u.userId})` : u.userId;
  }

  // ------------------------------------------------------------------ the forms

  protected addGoal(): void {
    this.open({ kind: 'goal', id: null, code: '', name: '', sortOrder: (this.data()?.goals.length ?? 0) + 1, isActive: true });
  }

  protected editGoal(g: MisGoal): void {
    this.open({ kind: 'goal', id: g.goalId, code: g.code, name: g.name, sortOrder: g.sortOrder, isActive: g.isActive });
  }

  protected addIndicator(goalId: number | null = null): void {
    this.open({
      kind: 'indicator', id: null, goalId: goalId ?? this.data()?.goals[0]?.goalId ?? null, code: '', name: '', indicatorKind: 'System', measure: '', unit: 'Count',
      targetScope: 'National', ownerId: null, greenAt: 100, amberAt: 80, sortOrder: 1, isActive: true, direction: 'Higher',
    });
  }

  protected editIndicator(i: MisIndicator): void {
    this.open({
      kind: 'indicator', id: i.indicatorId, goalId: i.goalId, code: i.code, name: i.name, indicatorKind: i.kind, measure: i.measure ?? '', unit: i.unit,
      targetScope: i.targetScope, ownerId: i.ownerId, greenAt: i.greenAt, amberAt: i.amberAt, sortOrder: i.sortOrder, isActive: i.isActive,
      direction: i.direction ?? 'Higher',
    });
  }

  protected addOwner(): void {
    this.open({ kind: 'owner', id: null, hasLogin: false, userId: '', name: '', designation: '', email: '', mobileNo: '', isActive: true });
  }

  protected editOwner(o: MisOwner): void {
    this.open({
      kind: 'owner', id: o.ownerId, hasLogin: !!o.userId, userId: o.userId ?? '', name: o.name, designation: o.designation ?? '', email: o.email ?? '',
      mobileNo: o.mobileNo ?? '', isActive: o.isActive,
    });
  }

  /** A login picked for an owner: its name, e-mail and mobile as the starting values. */
  protected pickUser(f: OwnerForm, userId: string): void {
    f.userId = userId;
    const u = this.data()?.users.find((x) => x.userId === userId);
    if (u) {
      f.name = f.name || u.userName || u.userId;
      f.email = f.email || u.email || '';
      f.mobileNo = f.mobileNo || u.mobileNo || '';
    }
  }

  private open(form: EditForm): void {
    this.formError.set('');
    this.success.set('');
    this.editing.set(form);
  }

  protected editTitle(f: EditForm): string {
    if (f.kind === 'goal') return f.id ? t('staff.mis.targets.form.editGoal', 'Edit goal') : t('staff.mis.targets.form.addGoal', 'Add goal');
    if (f.kind === 'indicator') return f.id ? t('staff.mis.targets.form.editIndicator', 'Edit indicator') : t('staff.mis.targets.form.addIndicator', 'Add indicator');
    return f.id ? t('staff.mis.targets.form.editOwner', 'Edit owner') : t('staff.mis.targets.form.addOwner', 'Add owner');
  }

  protected async saveForm(f: EditForm): Promise<void> {
    let call: () => Observable<MessageResponse>;
    if (f.kind === 'goal') {
      const body = { code: f.code.trim(), name: f.name.trim(), sortOrder: Number(f.sortOrder) || 0, isActive: f.isActive };
      call = () => (f.id ? this.http.put<MessageResponse>(`${MIS_TARGETS_API}/goals/${f.id}`, body) : this.http.post<MessageResponse>(`${MIS_TARGETS_API}/goals`, body));
    } else if (f.kind === 'indicator') {
      const system = f.indicatorKind === 'System';
      const body = {
        goalId: f.goalId, code: f.code.trim(), name: f.name.trim(), kind: f.indicatorKind, measure: system ? f.measure : null, unit: system ? null : f.unit,
        targetScope: f.targetScope, ownerId: f.ownerId || null, greenAt: Number(f.greenAt), amberAt: Number(f.amberAt), sortOrder: Number(f.sortOrder) || 0, isActive: f.isActive,
        direction: f.direction,
      };
      call = () => (f.id ? this.http.put<MessageResponse>(`${MIS_TARGETS_API}/indicators/${f.id}`, body) : this.http.post<MessageResponse>(`${MIS_TARGETS_API}/indicators`, body));
    } else {
      const body = {
        userId: f.hasLogin ? f.userId || null : null, name: f.name.trim(), designation: f.designation.trim() || null, email: f.email.trim() || null,
        mobileNo: f.mobileNo.trim() || null, isActive: f.isActive,
      };
      call = () => (f.id ? this.http.put<MessageResponse>(`${MIS_TARGETS_API}/owners/${f.id}`, body) : this.http.post<MessageResponse>(`${MIS_TARGETS_API}/owners`, body));
    }
    this.busy.set(true);
    this.formError.set('');
    try {
      const r = await firstValueFrom(call());
      this.editing.set(null);
      this.success.set(r.message);
      await this.load();
    } catch (err) {
      this.formError.set(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }

  protected openEntries(i: MisIndicator): void {
    this.entriesOf.set({ indicatorId: i.indicatorId, name: i.name, kind: i.kind, unit: i.unit, targetScope: i.targetScope, ownerName: i.ownerName });
  }

  // ------------------------------------------------------------------ the Admin's settings and "Freeze now"

  protected async saveSettings(): Promise<void> {
    const day = Number(this.settings.freezeDay);
    await this.act(() => this.http.put<MessageResponse>(`${MIS_TARGETS_API}/settings`, { monthlyMail: this.settings.monthlyMail, freezeDay: day }));
  }

  protected async freeze(): Promise<void> {
    if (!this.freezeMonth) return;
    const month = monthLabel(this.freezeMonth);
    if (!(await this.confirms.ask({
      title: t('staff.mis.targets.freeze.confirmTitle', 'Freeze {month}?', { month }),
      message: t('staff.mis.targets.freeze.confirmMessage', "{month}'s figures are kept as they are now and its values can no longer be changed. No mail is sent.", { month }),
      confirmLabel: t('staff.mis.targets.freeze.confirmButton', 'Freeze'),
    }))) return;
    await this.act(() => this.http.post<MessageResponse>(`${MIS_TARGETS_API}/freeze`, { month: this.freezeMonth }));
  }

  private async act(call: () => Observable<MessageResponse>): Promise<void> {
    this.busy.set(true);
    this.error.set('');
    this.success.set('');
    try {
      const r = await firstValueFrom(call());
      this.success.set(r.message);
      await this.load();
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }
}
